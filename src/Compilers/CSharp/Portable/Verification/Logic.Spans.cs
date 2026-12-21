// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>
    /// <c>Span&lt;T&gt;</c> and <c>ReadOnlySpan&lt;T&gt;</c>: an array, the index of the first element, and the length. The two types
    /// have the same values, so that a conversion changes nothing.
    /// </summary>
    internal sealed partial class Logic
    {
        internal static readonly Sort Span = new("Span[]");

        private static readonly ImmutableArray<Variable> s_spanItems = [new("Span[].Array", Ref), new("Span[].Start", Sort.Int), new("Span[].Length", Sort.Int)];

        internal static bool IsSpan(TypeSymbol? type) => type is not null && (type.IsSpan() || type.IsReadOnlySpan());

        internal static TypeWithAnnotations GetSpanElementType(TypeSymbol type) => ((NamedTypeSymbol)type).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics[0];

        /// <summary>The type of the array that contains the elements.</summary>
        internal static ArrayTypeSymbol GetSpanArrayType(TypeSymbol type) => ArrayTypeSymbol.CreateSZArray(type.OriginalDefinition.ContainingAssembly, GetSpanElementType(type));

        internal static Expr CreateSpan(Expr array, Expr start, Expr length) => Expr.Apply("Span[].new", Span, array, start, length);

        internal static Expr SpanArray(Expr span) => GetSpanItem(span, 0);

        internal static Expr SpanStart(Expr span) => GetSpanItem(span, 1);

        internal static Expr SpanLength(Expr span) => GetSpanItem(span, 2);

        // The solver finds the triggers more easily when the items of a known span are already replaced.
        private static Expr GetSpanItem(Expr span, int index)
            => span is Application { Function: "Span[].new" } known ? known.Arguments[index] : Expr.Apply(s_spanItems[index].Name, s_spanItems[index].Sort, span);

        private Sort DeclareSpan()
        {
            if (!Program.Datatypes.Any(d => d.Sort == Span))
                Program.Datatypes.Add(new Datatype(Span, [new Constructor("Span[].new", s_spanItems)]));

            return Span;
        }

        private bool _hasLengthOfNull;

        /// <summary>All the elements of an array. A null array gives an empty span.</summary>
        internal Expr SpanOf(Expr array)
        {
            DeclareSpan();

            // The code cannot read the length of a null array, so that it can be any number: this one is the length of the span.
            if (!_hasLengthOfNull)
                Program.Axioms.Add(Expr.Equal(ArrayLength(Null), Expr.Int(0)));

            _hasLengthOfNull = true;
            return CreateSpan(array, Expr.Int(0), ArrayLength(array));
        }

        internal static Expr Slice(Expr span, Expr start, Expr length) => CreateSpan(SpanArray(span), SpanStart(span) + start, length);

        /// <summary>
        /// The sequence of the elements. An element is read through it, because the axioms of the sequences relate the elements of a
        /// slice to the ones of the span: the solver would not find these indexes by itself.
        /// </summary>
        internal Expr SpanElements(Expr heap, Expr span, TypeSymbol type, SyntaxNode? syntax = null)
        {
            // Gives the solver the facts about the elements of this type of array.
            ReadElement(s_heap, s_reference, s_index, GetSpanArrayType(type), syntax);
            var elements = ArrayElements(heap, SpanArray(span), GetSort(GetSpanElementType(type).Type, syntax));
            var element = elements.Sort.Arguments[0];
            return Expr.Apply($"seq.take<{element}>", elements.Sort, Expr.Apply($"seq.drop<{element}>", elements.Sort, elements, SpanStart(span)), SpanLength(span));
        }

        /// <summary>
        /// Says something true of the elements of the spans that a quantifier reads. The solver only follows an element from a state to
        /// the next one when the two sequences appear outside of the quantifiers.
        /// </summary>
        private static Expr MentionSpans(Expr formula)
        {
            var bound = formula.DescendantsAndSelf().OfType<Quantifier>().SelectMany(q => q.Variables).ToImmutableHashSet();
            var spans = formula.DescendantsAndSelf().Where(e => isSpan(e) && !e.DescendantsAndSelf().Any(v => v is Variable variable && bound.Contains(variable))).Distinct();
            return Expr.And([formula, .. spans.Select(s => Expr.Int(0) <= SequenceLength(s))]);

            static bool isSpan(Expr expression)
                => expression is Application { Function: var take, Arguments: [Application { Function: var drop, Arguments: [Application { Function: var elements }, _] }, _] }
                    && take.StartsWith("seq.take<", StringComparison.Ordinal) && drop.StartsWith("seq.drop<", StringComparison.Ordinal) && elements.StartsWith("array.elements<", StringComparison.Ordinal);
        }

        /// <summary>A part of a span or of an array: the span, and what the operation requires.</summary>
        /// <returns>null when the node is not one of these operations.</returns>
        internal (Expr Value, Expr IsValid)? GetPart(BoundExpression node, Scope scope)
        {
            Expr source;
            ImmutableArray<Expr> bounds;
            switch (node)
            {
                case BoundCall { Method: { Name: "Slice" } method, ReceiverOpt: { } receiver } call when IsSpan(method.ContainingType):
                    source = Translate(receiver, scope);
                    bounds = translateAll(GetArguments(call));
                    break;

                case BoundCall { Method: { Name: "AsSpan", ContainingType.Name: "MemoryExtensions" } } call when _contracts.IsIntrinsic(call.Method):
                    var arguments = translateAll(GetArguments(call));
                    source = SpanOf(arguments[0]);
                    bounds = arguments.RemoveAt(0);
                    break;

                case BoundObjectCreationExpression creation when IsSpan(creation.Type) && _contracts.IsIntrinsic(creation.Constructor):
                    if (creation.Arguments.IsEmpty)
                        return (GetDefaultValue(scope.Substitute(creation.Type), node.Syntax), Expr.True);

                    var values = translateAll(GetArguments(creation.Arguments, creation.ArgsToParamsOpt, creation.Expanded, creation.Constructor.Parameters, node));
                    source = SpanOf(values[0]);
                    bounds = values.RemoveAt(0);
                    break;

                case BoundImplicitIndexerAccess { Argument: BoundRangeExpression range } access when IsSpan(access.Receiver.Type):
                    source = Translate(access.Receiver, scope);
                    var start = range.LeftOperandOpt is null ? Expr.Int(0) : GetIndex(range.LeftOperandOpt, source, scope);
                    var end = range.RightOperandOpt is null ? SpanLength(source) : GetIndex(range.RightOperandOpt, source, scope);
                    bounds = [start, end - start];
                    break;

                default:
                    return null;
            }

            if (bounds.IsEmpty)
                return (source, Expr.True);

            var length = bounds.Length == 2 ? bounds[1] : SpanLength(source) - bounds[0];
            return (Slice(source, bounds[0], length), Expr.And(Expr.Int(0) <= bounds[0], Expr.Int(0) <= length, bounds[0] + length <= SpanLength(source)));

            ImmutableArray<Expr> translateAll(ImmutableArray<BoundExpression> nodes) => nodes.SelectAsArray(n => Translate(n, scope));
        }

        /// <summary>The number in an index like <c>i</c> or <c>^i</c>, which is written where it is used.</summary>
        internal static (BoundExpression Operand, bool IsFromEnd) GetIndexOperand(BoundExpression node) => node switch
        {
            BoundFromEndIndexExpression { Operand: { Type.SpecialType: SpecialType.System_Int32 } operand } => (operand, true),
            BoundConversion { Operand: { Type.SpecialType: SpecialType.System_Int32 } operand } => (operand, false),
            _ => throw Unsupported(node, "a variable of type 'Index' or 'Range'"),
        };

        internal Expr GetIndex(BoundExpression node, Expr span, Scope scope)
        {
            var (operand, isFromEnd) = GetIndexOperand(node);
            var value = Translate(operand, scope);
            return isFromEnd ? SpanLength(span) - value : value;
        }

        /// <summary>The object that contains what a frame item stands for. A set of objects is returned as it is.</summary>
        internal static Expr GetObject(Expr item) => item.Sort == Span ? SpanArray(item) : item;

        /// <summary>A location belongs to a frame, whose items are objects, sets of objects and spans.</summary>
        internal static Expr IsIn(Expr reference, Expr field, ImmutableArray<Expr> frame)
            => Expr.Or(frame.Select(item =>
            {
                if (item.Sort != Span)
                    return IsIn(reference, [item]);

                var index = Expr.Apply("element.index", Sort.Int, field);
                return Expr.And(
                    Expr.Equal(reference, SpanArray(item)), Expr.Equal(field, Element(index)), SpanStart(item) <= index, index < SpanStart(item) + SpanLength(item));
            }));

        /// <summary>The first span is a part of the second one.</summary>
        private static Expr IsPartOf(Expr span, Expr other)
            => Expr.And(
                Expr.Equal(SpanArray(span), SpanArray(other)), SpanStart(other) <= SpanStart(span), SpanStart(span) + SpanLength(span) <= SpanStart(other) + SpanLength(other));
    }
}
