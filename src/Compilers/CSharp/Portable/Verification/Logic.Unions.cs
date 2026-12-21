// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Roslyn.Utilities;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>
    /// A union of C# 15 is a datatype: one of the cases with its content, or the empty value of <c>default(U)</c>, whose
    /// <c>Value</c> is null. The type of the union excludes the empty value, like <c>string</c> excludes null.
    /// </summary>
    internal sealed partial class Logic
    {
        private readonly Dictionary<TypeSymbol, (Sort Sort, ImmutableArray<TypeSymbol> Cases)> _unions = new(Symbols.SymbolEqualityComparer.IgnoringNullable);

        /// <summary>A struct that is a union. The members of a custom union class are those of an ordinary object.</summary>
        internal static bool IsUnion(TypeSymbol? type) => type is NamedTypeSymbol { IsUnionType: true, TypeKind: TypeKind.Struct };

        /// <summary>The default value of the type contains the empty value of a union.</summary>
        internal static bool ContainsUnion(TypeSymbol type)
            => IsUnion(type) || type.IsTupleType && ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations.Any(t => ContainsUnion(t.Type));

        /// <summary>
        /// The members of a union are not interpreted: <c>Value</c> can be null and has the type <c>object</c>, and the others are
        /// those of <c>ValueType</c>.
        /// </summary>
        internal static void ThrowIfUnionMember(BoundExpression node)
        {
            var (receiver, member) = node switch
            {
                BoundPropertyAccess property => (property.ReceiverOpt, (Symbol)property.PropertySymbol),
                BoundCall call => (call.ReceiverOpt, call.Method),
                _ => (null, null),
            };

            if (IsUnion(receiver?.Type))
                throw Unsupported(node, $"the member '{member!.Name}' of the union '{GetTypeName(receiver!.Type!)}'");
        }

        private (Sort Sort, ImmutableArray<TypeSymbol> Cases) GetUnion(TypeSymbol type, SyntaxNode? syntax)
        {
            if (_unions.TryGetValue(type, out var union))
                return union;

            var cases = _contracts.GetUnionCases((NamedTypeSymbol)type);
            if (cases.IsDefault)
                throw new UnsupportedConstructException(syntax, $"the union '{GetTypeName(type)}', which is not a 'union' declaration of this project without members whose cases are disjoint,");

            // The sort is registered first: a case can be a datatype that contains the union.
            var sort = new Sort(GetName(GetTypeName(type).Replace('<', '{').Replace('>', '}'), type));
            union = (sort, cases);
            _unions.Add(type, union);
            int position = Program.Datatypes.Count;
            var constructors = cases.SelectAsArray(c => new Constructor(GetCaseName(sort, c), [new Variable(GetCaseName(sort, c) + ".Value", GetSort(c, syntax))]));
            Program.Datatypes.Insert(position, new Datatype(sort, constructors.Insert(0, new Constructor(sort + ".default", []))));
            return union;
        }

        private static string GetCaseName(Sort sort, TypeSymbol @case) => $"{sort}.{GetTypeName(@case).Replace('<', '{').Replace('>', '}')}";

        /// <summary>The value of <c>default(U)</c>.</summary>
        internal Expr GetEmptyUnion(TypeSymbol type, SyntaxNode? syntax = null)
        {
            var sort = GetUnion(type, syntax).Sort;
            return Expr.Apply(sort + ".default", sort);
        }

        private Expr IsCase(Expr value, TypeSymbol @case) => Expr.Apply("is-" + GetCaseName(value.Sort, @case), Sort.Bool, value);

        private Expr GetContent(Expr value, TypeSymbol @case) => Expr.Apply(GetCaseName(value.Sort, @case) + ".Value", GetSort(@case), value);

        /// <summary>The conversion of a value of a case: a null content gives the empty value, like at run time.</summary>
        private Expr CreateUnion(Expr content, TypeSymbol @case, TypeSymbol type, SyntaxNode syntax)
        {
            var (sort, cases) = GetUnion(type, syntax);
            var known = cases.FirstOrDefault(c => c.Equals(@case, TypeCompareKind.AllIgnoreOptions))
                ?? throw new UnsupportedConstructException(syntax, $"the conversion from '{GetTypeName(@case)}' to the union '{GetTypeName(type)}'");

            var created = Expr.Apply(GetCaseName(sort, known), sort, content);
            return GetNull(known) is { } none ? Expr.If(Expr.Equal(content, none), GetEmptyUnion(type), created) : created;
        }

        /// <summary>The conversion of a case to the union, whose result is checked like a value that can be null.</summary>
        private Expr ConvertToUnion(BoundConversion node, Scope scope)
        {
            var type = scope.Substitute(node.Type);

            // A conversion to U? is made of a conversion to U, whose result the conversion to U? checks.
            if (!IsUnion(type) || node.Conversion.Method is not { ParameterCount: 1 } constructor)
                throw Unsupported(node, $"this conversion to the union '{GetTypeName(type)}'");

            GetUnion(type, node.Syntax);
            if (node.Operand.ConstantValueOpt is { IsNull: true })
                return GetEmptyUnion(type, node.Syntax);

            var @case = scope.Substitute(constructor.Parameters[0].Type);
            if (node.Operand.Type is not { } source || !scope.Substitute(source).Equals(@case, TypeCompareKind.AllIgnoreOptions))
                throw Unsupported(node, $"this conversion to the union '{GetTypeName(type)}'");

            return CreateUnion(Translate(node.Operand, scope), @case, type, node.Syntax);
        }

        /// <summary><c>new U(a)</c> is the conversion of <c>a</c>, and <c>new U()</c> is the empty value.</summary>
        private Expr CreateUnion(BoundObjectCreationExpression node, ImmutableArray<Expr> arguments, Scope scope)
        {
            var type = scope.Substitute(node.Type);
            if (arguments is not [var content] || node.InitializerExpressionOpt is not null)
                throw Unsupported(node, $"the empty value of the union '{GetTypeName(type)}'");

            return CreateUnion(content, scope.Substitute(node.Constructor.Parameters[0].Type), type, node.Syntax);
        }

        /// <summary>The value is not empty when its type says so, and its content has the type of its case.</summary>
        private Expr GetUnionFacts(Expr value, TypeWithAnnotations type, Expr? heap, bool isGhost, bool isNullChecked)
        {
            var cases = GetUnion(type.Type, null).Cases;
            return Expr.And(
                isNullChecked && IsNonNullable(type) ? Expr.Not(Expr.Equal(value, GetEmptyUnion(type.Type))) : Expr.True,
                Expr.And(cases.Select(c => Expr.Implies(IsCase(value, c), GetFacts(GetContent(value, c), TypeWithAnnotations.Create(c, NullableAnnotation.NotAnnotated), heap, isGhost)))));
        }

        /// <summary>
        /// A pattern on a union tests its content, like <c>u.Value is T</c>: one of the cases whose content can match it holds, and
        /// its content matches. The variables of the pattern get the content of that case.
        /// </summary>
        private Expr MatchUnion(Expr value, TypeSymbol type, BoundPattern pattern, Scope scope)
        {
            var cases = GetUnion(type, pattern.Syntax).Cases;

            // Only the empty value has no content.
            if (pattern is BoundConstantPattern { ConstantValue.IsNull: true })
                return Expr.Equal(value, GetEmptyUnion(type));

            // The type that the content must have: a constant or a relational pattern tests the type of its value first.
            var tested = pattern switch
            {
                BoundConstantPattern constant => constant.Value.Type,
                BoundRelationalPattern relational => relational.Value.Type,
                BoundTypePattern typePattern => typePattern.DeclaredType.Type,
                BoundDeclarationPattern { IsVar: false } declaration => declaration.DeclaredType.Type,
                BoundRecursivePattern { DeclaredType: { } declared } => declared.Type,
                _ => null,
            };

            var conditions = new List<Expr>();
            var variables = new Dictionary<Symbol, Expr>(ReferenceEqualityComparer.Instance);
            foreach (var @case in cases)
            {
                if (tested is not null && !_contracts.CanBeOfType(@case, scope.Substitute(tested)))
                    continue;

                var isCase = IsCase(value, @case);
                var before = new Dictionary<Symbol, Expr>(_patternVariables, ReferenceEqualityComparer.Instance);
                conditions.Add(Expr.And(isCase, Match(GetContent(value, @case), @case, pattern, scope, isContent: true)));
                foreach (var (variable, part) in _patternVariables)
                {
                    if (before.TryGetValue(variable, out var previous) && ReferenceEquals(previous, part))
                        continue;

                    if (!variables.TryGetValue(variable, out var other))
                        variables[variable] = part;
                    else if (other.Sort == part.Sort)
                        variables[variable] = Expr.If(isCase, part, other);
                    else
                        throw Unsupported(pattern, "a pattern variable that gets the content of cases of different types");
                }
            }

            foreach (var (variable, part) in variables)
                _patternVariables[variable] = part;

            return Expr.Or(conditions);
        }

        private Expr GetUnionNumberFacts(Expr value, TypeSymbol type)
            => Expr.And(GetUnion(type, null).Cases.Select(c => Expr.Implies(IsCase(value, c), GetNumberFacts(GetContent(value, c), c))));
    }
}
