// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The expressions of the code, whose effects happen in the order of C#.
    internal sealed partial class MemberVerifier
    {
        private readonly Dictionary<BoundExpression, bool> _hasEffects = new(ReferenceEqualityComparer.Instance);

        /// <summary>The evaluation changes the state, calls a member that is not pure, or creates an object.</summary>
        private bool HasEffects(BoundExpression node)
        {
            if (_hasEffects.TryGetValue(node, out bool result))
                return result;

            result = node switch
            {
                _ when node.ConstantValueOpt is not null => false,
                BoundAssignmentOperator or BoundCompoundAssignmentOperator or BoundIncrementOperator or BoundNullCoalescingAssignmentOperator
                    or BoundDeconstructionAssignmentOperator or BoundArrayCreation or BoundStackAllocArrayCreationBase or BoundThrowExpression or BoundInterpolatedString or BoundAwaitExpression => true,
                BoundConditionalOperator conditional => HasEffects(conditional.Condition) || HasEffects(conditional.Consequence) || HasEffects(conditional.Alternative),
                BoundNullCoalescingOperator coalescing => HasEffects(coalescing.LeftOperand) || HasEffects(coalescing.RightOperand),
                BoundConditionalAccess access => HasEffects(access.Receiver) || HasEffects(access.AccessExpression),
                BoundSwitchExpression switchExpression => HasEffects(switchExpression.Expression) || switchExpression.SwitchArms.Any(a => HasEffects(a.Value) || a.WhenClause is not null && HasEffects(a.WhenClause)),
                BoundContractExpression => false,
                BoundConversion { Conversion.Kind: ConversionKind.AnonymousFunction } => false,
                BoundCollectionExpression collection when ContractManager.GetGhostCollection(collection.Type) == GhostCollectionKind.None => true,
                _ => GetEffectiveCallee(node) is not null || GetOperands(node).Any(HasEffects),
            };
            _hasEffects.Add(node, result);
            return result;
        }

        /// <summary>The member that the node itself calls, when it is not a pure one.</summary>
        private MethodSymbol? GetEffectiveCallee(BoundExpression node)
        {
            var callee = node switch
            {
                BoundCall call when ContractManager.IsPreludeType(call.Method.ContainingType, "ContractFunctions") => null,
                BoundCall call => call.Method,
                BoundPropertyAccess property => property.PropertySymbol.GetOwnOrInheritedGetMethod(),
                BoundIndexerAccess indexer => indexer.Indexer.GetOwnOrInheritedGetMethod(),
                BoundObjectCreationExpression creation => creation.Constructor,
                BoundUnaryOperator unary => unary.MethodOpt,
                BoundBinaryOperator binary => binary.BinaryOperatorMethod,
                _ => null,
            };

            return callee is null || _contracts.IsUsableInSpecification(node, callee) || _contracts.IsDatatype(callee.ContainingType) && _contracts.IsPositionalConstructor(callee) ? null : callee;
        }

        private ImmutableArray<Expr> EvaluateAll(ImmutableArray<BoundExpression> nodes)
        {
            var result = ImmutableArray.CreateBuilder<Expr>(nodes.Length);
            for (int i = 0; i < nodes.Length; i++)
            {
                var value = Evaluate(nodes[i]);
                result.Add(nodes.Skip(i + 1).Any(HasEffects) ? Snapshot(value) : value);
            }

            return result.MoveToImmutable();
        }

        /// <summary>Emits the effects and the checks of an expression, and returns its value in the state that follows.</summary>
        private Expr Evaluate(BoundExpression node, bool isUsed = true)
        {
            if (!HasEffects(node))
            {
                CheckWellFormed(node, CurrentScope, CurrentContext);
                var value = _logic.Translate(node, WithTracking(CurrentScope));
                AssignPatternVariables(node);
                return value;
            }

            CheckBranchViews(node, CurrentScope);
            switch (node)
            {
                case BoundAssignmentOperator { IsRef: false } assignment:
                    return EvaluateAssignment(assignment, isUsed);

                case BoundCompoundAssignmentOperator compound:
                    return EvaluateCompoundAssignment(compound, isUsed);

                case BoundIncrementOperator increment:
                    return EvaluateIncrement(increment, isUsed);

                case BoundNullCoalescingAssignmentOperator coalescing:
                    return EvaluateCoalescingAssignment(coalescing);

                case BoundDeconstructionAssignmentOperator deconstruction:
                    return EvaluateDeconstruction(deconstruction);

                case BoundArrayCreation array:
                    return EvaluateArrayCreation(array);

                case BoundConvertedStackAllocExpression stackAlloc when Logic.IsSpan(stackAlloc.Type):
                    return EvaluateStackAlloc(stackAlloc);

                case BoundCollectionExpression { CollectionTypeKind: CollectionExpressionTypeKind.Array or CollectionExpressionTypeKind.Span or CollectionExpressionTypeKind.ReadOnlySpan } collection:
                    if (collection.Elements.Any(e => e is not BoundExpression))
                        throw Logic.Unsupported(node, "a spread element in an array");

                    var elements = collection.Elements.SelectAsArray(e => (BoundExpression)e);
                    bool isSpan = Logic.IsSpan(collection.Type);
                    var created = CreateArray(node, isSpan ? Logic.GetSpanArrayType(collection.Type) : (ArrayTypeSymbol)collection.Type, EvaluateAll(elements), elements);
                    return isSpan ? _logic.SpanOf(created) : created;

                case BoundInterpolatedString interpolation:
                    return EvaluateInterpolation(interpolation);

                case BoundAwaitExpression awaitExpression:
                    return EvaluateAwait(awaitExpression);

                case BoundThrowExpression throwExpression:
                    EvaluateThrow(throwExpression.Expression, node);
                    return CreateTemporary("unreachable", _logic.GetSort(node.Type ?? throw Logic.Unsupported(node, "this 'throw' expression")));

                case BoundConversion { Operand: BoundThrowExpression throwExpression }:
                    EvaluateThrow(throwExpression.Expression, node);
                    return CreateTemporary("unreachable", _logic.GetSort(node.Type!));

                case BoundBinaryOperator binary when binary.OperatorKind.IsLogical() && HasEffects(binary.Right):
                    var left = Evaluate(binary.Left);
                    bool isAnd = binary.OperatorKind.Operator() == BinaryOperatorKind.And;
                    return Choose(isAnd ? left : Expr.Not(left), Sort.Bool, () => Evaluate(binary.Right), () => Expr.Bool(!isAnd));

                case BoundConditionalOperator conditional:
                    return Choose(
                        Evaluate(conditional.Condition), _logic.GetSort(conditional.Type, node.Syntax), () => Evaluate(conditional.Consequence), () => Evaluate(conditional.Alternative));

                case BoundNullCoalescingOperator coalescing:
                    var operand = Snapshot(Evaluate(coalescing.LeftOperand));
                    var scope = WithValue(coalescing.LeftOperand, operand);
                    return Choose(
                        IsNull(coalescing.LeftOperand, scope), _logic.GetSort(coalescing.Type, node.Syntax),
                        () => Evaluate(coalescing.RightOperand),
                        () => _logic.ConvertCoalesced(coalescing, operand, scope));

                case BoundConditionalAccess access:
                    return EvaluateConditionalAccess(access);

                case BoundSwitchExpression switchExpression:
                    return EvaluateSwitch(switchExpression);
            }

            var operands = GetOperands(node);
            var values = EvaluateAll(operands);
            var callee = GetEffectiveCallee(node);
            if (callee is null)
            {
                var inner = CurrentScope with { Values = AddValues(CurrentScope.Values, operands, values) };
                CheckWellFormed(node, inner, CurrentContext);
                var value = _logic.Translate(node, WithTracking(inner));
                AssignPatternVariables(node);
                return value;
            }

            if (node is BoundObjectCreationExpression creation)
                return EvaluateCreation(creation, callee, values);

            var instance = node switch
            {
                BoundCall call => GetInstance(call),
                BoundPropertyAccess { PropertySymbol.IsStatic: false } property => property.ReceiverOpt,
                BoundIndexerAccess indexer => indexer.ReceiverOpt,
                _ => null,
            };
            var receiver = instance is null ? null : values[0];
            if (instance is not null)
            {
                CheckNotNull(instance, CurrentScope with { Values = AddValues(CurrentScope.Values, operands, values) }, CurrentContext);
                operands = operands.RemoveAt(0);
                values = values.RemoveAt(0);
            }

            if (callee.MethodKind == MethodKind.Constructor && callee.ContainingType.SpecialType == SpecialType.System_Object)
                return Expr.True;

            var (arguments, nodes, targets) = node switch
            {
                BoundCall call => SortArguments(call.Arguments, values, call.ArgsToParamsOpt, call.ArgumentRefKindsOpt, call.Expanded, callee, node),
                BoundIndexerAccess indexer => SortArguments(indexer.Arguments, values, indexer.ArgsToParamsOpt, indexer.ArgumentRefKindsOpt, indexer.Expanded, callee, node),
                _ => (values, operands, []),
            };
            return callee.MethodKind == MethodKind.LocalFunction ? EvaluateLocalCall(node, callee, arguments, nodes) : EmitCall(node, callee, receiver, arguments, nodes, targets) ?? Expr.True;
        }

        /// <summary>
        /// The text is unknown, and each evaluation gives another one: the format of a number depends on the current culture,
        /// which is not a part of the state that the contracts describe.
        /// </summary>
        private Expr EvaluateInterpolation(BoundInterpolatedString node)
        {
            Logic.ThrowIfErroneous(node);
            if (_isPure)
                throw Logic.UnsupportedInterpolation(node);

            // A handler of the project would run its own code.
            if (node.InterpolationData?.BuilderType is { DeclaringCompilation: not null })
                throw Logic.Unsupported(node, "an interpolated string with a handler of the project");

            var holes = ContractTreeWalker.GetHoles(node);
            foreach (var (value, syntax) in holes)
            {
                if (syntax is not { AlignmentClause: null, FormatClause: null })
                    throw Logic.Unsupported(value, "an alignment or a format in an interpolated string");

                // The other types would call a method 'ToString' that is not known. An enumeration has no special type.
                if (value.Type is not { SpecialType: SpecialType.System_String or SpecialType.System_Boolean or SpecialType.System_Decimal } && Logic.GetRange(value.Type?.SpecialType ?? SpecialType.None) is null)
                    throw Logic.Unsupported(value, $"a value of type '{value.Type}' in an interpolated string");
            }

            EvaluateAll(holes.SelectAsArray(h => h.Value));
            var result = CreateTemporary("text", _logic.GetSort(node.Type!, node.Syntax));
            Emit(new Havoc(result));
            Assume(Expr.Not(Expr.Equal(result, _logic.GetNull(node.Type!)!)));
            return result;
        }

        private static IReadOnlyDictionary<BoundExpression, Expr> AddValues(IReadOnlyDictionary<BoundExpression, Expr>? existing, ImmutableArray<BoundExpression> nodes, ImmutableArray<Expr> values)
        {
            var result = new Dictionary<BoundExpression, Expr>(ReferenceEqualityComparer.Instance);
            foreach (var pair in existing ?? ImmutableDictionary<BoundExpression, Expr>.Empty)
                result.Add(pair.Key, pair.Value);

            for (int i = 0; i < nodes.Length; i++)
                result[nodes[i]] = values[i];

            return result;
        }

        private Scope WithValue(BoundExpression node, Expr value) => CurrentScope with { Values = AddValues(CurrentScope.Values, [node], [value]) };

        /// <summary>Evaluates one of two expressions.</summary>
        private Expr Choose(Expr condition, Sort sort, Func<Expr> consequence, Func<Expr> alternative)
        {
            var result = CreateTemporary("choice", sort);
            var origin = _block;
            condition = Snapshot(condition, "condition");
            var end = CreateBlock("choice");
            foreach (var (guard, evaluate) in new[] { (condition, consequence), (Expr.Not(condition), alternative) })
            {
                _block = origin;
                MoveTo(CreateBlock("case"));
                Assume(guard);
                var value = evaluate();
                Assign(result, value.Sort == sort ? value : throw new UnsupportedConstructException(null, "this conversion"));
                _block.Successors.Add(end);
            }

            StartBlock(end);
            return result;
        }

        private Expr EvaluateConditionalAccess(BoundConditionalAccess node)
        {
            var scope = WithValue(node.Receiver, Snapshot(Evaluate(node.Receiver)));
            var type = scope.Substitute(node.Type);
            bool hasValue = !type.IsVoidType();
            return Choose(
                IsNull(node.Receiver, scope), hasValue ? _logic.GetSort(type, node.Syntax) : Sort.Bool,
                () => hasValue ? _logic.GetNull(type) ?? throw Logic.Unsupported(node, "this '?.' operator") : Expr.True,
                () =>
                {
                    var outer = CurrentScope;
                    CurrentScope = _logic.BindConditionalReceiver(node, scope);
                    var value = Evaluate(node.AccessExpression, isUsed: hasValue);
                    CurrentScope = CurrentScope with { ConditionalReceiver = outer.ConditionalReceiver, Values = outer.Values };
                    return !hasValue ? Expr.True : _logic.WrapNullable(value, type);
                });
        }

        /// <summary>The variables that the patterns declare can be used after the expression, when its parts have changed.</summary>
        private void AssignPatternVariables(BoundExpression node)
        {
            foreach (var local in PatternVariableCollector.Collect(node))
            {
                if (_logic.TakePatternVariable(local) is { } value)
                {
                    // Without a match, the value may not have the type of the variable, whose facts a loop supposes: it stays unknown.
                    var variable = _logic.GetLocal(local, CurrentScope);
                    value = Snapshot(value);
                    Emit(new Havoc(variable));
                    Assume(Expr.Implies(GetLocalFacts(local, value), Expr.Equal(variable, value)));
                    AddLocal(local);
                }
            }
        }

        private void AddLocal(LocalSymbol local)
        {
            if (local.Name is not (null or "") && !_locals.Contains(local))
                _locals = _locals.Add(local);
        }

        private sealed class PatternVariableCollector : BoundTreeWalkerWithStackGuardWithoutRecursionOnTheLeftOfBinaryOperator
        {
            private readonly List<LocalSymbol> _locals = [];

            internal static List<LocalSymbol> Collect(BoundNode node)
            {
                var collector = new PatternVariableCollector();
                collector.Visit(node);
                return collector._locals;
            }

            public override BoundNode? VisitDeclarationPattern(BoundDeclarationPattern node)
            {
                Add(node.Variable);
                return base.VisitDeclarationPattern(node);
            }

            public override BoundNode? VisitRecursivePattern(BoundRecursivePattern node)
            {
                Add(node.Variable);
                return base.VisitRecursivePattern(node);
            }

            public override BoundNode? VisitLambda(BoundLambda node) => null;

            private void Add(Symbol? symbol)
            {
                if (symbol is LocalSymbol local)
                    _locals.Add(local);
            }
        }

        private (ImmutableArray<Expr>, ImmutableArray<BoundExpression>, ImmutableArray<Target?>) SortArguments(
            ImmutableArray<BoundExpression> nodes, ImmutableArray<Expr> values, ImmutableArray<int> argsToParams, ImmutableArray<RefKind> refKinds, bool expanded, MethodSymbol method, BoundExpression node)
        {
            var sorted = Logic.GetArguments(nodes, argsToParams, expanded, method.Parameters, node);
            var arguments = sorted.SelectAsArray(n => values[nodes.IndexOf(n)]);
            var targets = sorted.SelectAsArray(n =>
            {
                var kind = refKinds.IsDefault ? RefKind.None : refKinds[nodes.IndexOf(n)];
                if (kind is not (RefKind.Ref or RefKind.Out))
                    return null;

                // Two names for one variable would hide the effects of an assignment.
                if (n is not (BoundLocal or BoundParameter or BoundDiscardExpression) || n is not BoundDiscardExpression && sorted.Count(other => other.ExpressionSymbol == (object?)n.ExpressionSymbol) > 1)
                    throw Logic.Unsupported(n, "a 'ref' argument that is not a distinct variable");

                return EvaluateTarget(n, isStable: true);
            });
            return (arguments, sorted, targets);
        }

        #region Assignments

        /// <summary>A location whose object and index are evaluated.</summary>
        private sealed record Target(BoundExpression Node)
        {
            public Variable? Variable { get; init; }
            public Expr? Reference { get; init; }
            public FieldSymbol? Field { get; init; }
            public Expr? Index { get; init; }

            /// <summary>The type of the array that contains the element. The reference is this array, or a span.</summary>
            public ArrayTypeSymbol? ArrayType { get; init; }

            public MethodSymbol? Getter { get; init; }
            public MethodSymbol? Setter { get; init; }
            public ImmutableArray<Expr> Arguments { get; init; } = [];
            public ImmutableArray<BoundExpression> ArgumentNodes { get; init; } = [];
            public TypeWithAnnotations Type { get; init; }
            public SubsetType? Subset { get; init; }
        }

        /// <param name="isStable">No code runs between the evaluation of the location and its use.</param>
        private Target EvaluateTarget(BoundExpression node, bool isStable)
        {
            var type = TypeWithAnnotations.Create(node.Type);
            switch (node)
            {
                case BoundLocal { LocalSymbol: { RefKind: RefKind.None } local }:
                    return new Target(node) { Variable = _logic.GetLocal(local, CurrentScope), Type = local.TypeWithAnnotations, Subset = _contracts.GetSubsetType(local) };

                case BoundParameter { ParameterSymbol: var parameter }:
                    return new Target(node) { Variable = (Variable)CurrentScope.Variables[parameter], Type = ContractManager.GetVariableType(parameter), Subset = _contracts.GetSubsetType(parameter) };

                case BoundDiscardExpression:
                    return new Target(node) { Type = TypeWithAnnotations.Create(node.Type, NullableAnnotation.Annotated) };

                case BoundFieldAccess { FieldSymbol: var field }:
                    if (field.ContainingType.IsTupleType)
                        throw Logic.Unsupported(node, "the assignment of an element of a tuple");

                    return new Target(node)
                    {
                        Reference = field.IsStatic ? _logic.GetStaticObject(field.ContainingType) : evaluateReceiver(((BoundFieldAccess)node).ReceiverOpt!),
                        Field = field,
                        Type = field.TypeWithAnnotations,
                        Subset = _logic.GetSubsetType(field),
                    };

                case BoundPropertyAccess { PropertySymbol: var property }:
                    var receiver = ((BoundPropertyAccess)node).ReceiverOpt;
                    if (_contracts.GetStoredField(property) is { } backingField)
                    {
                        return new Target(node)
                        {
                            Reference = property.IsStatic ? _logic.GetStaticObject(property.ContainingType) : evaluateReceiver(receiver!),
                            Field = backingField.AsMember(property.ContainingType),
                            Type = property.TypeWithAnnotations,
                            Subset = _contracts.GetSubsetType(property),
                        };
                    }

                    return new Target(node)
                    {
                        Reference = property.IsStatic ? null : evaluateReceiver(receiver!),
                        Getter = property.GetOwnOrInheritedGetMethod(),
                        Setter = property.GetOwnOrInheritedSetMethod(),
                        Type = property.TypeWithAnnotations,
                    };

                case BoundIndexerAccess { ReceiverOpt: { Type: { } spanType } spanNode, Arguments: [var position] } when Logic.IsSpan(spanType):
                    return createElement(spanNode, spanType, position, isFromEnd: false);

                case BoundImplicitIndexerAccess { Receiver: { Type: { } receiverType } spanReceiver, Argument: not BoundRangeExpression and var argument } when Logic.IsSpan(receiverType):
                    var (operand, isFromEnd) = Logic.GetIndexOperand(argument);
                    return createElement(spanReceiver, receiverType, operand, isFromEnd);

                case BoundIndexerAccess indexer:
                    var reference = evaluateReceiver(indexer.ReceiverOpt!);
                    var (arguments, nodes, _) = SortArguments(
                        indexer.Arguments, EvaluateAll(indexer.Arguments).SelectAsArray(keep), indexer.ArgsToParamsOpt, indexer.ArgumentRefKindsOpt, indexer.Expanded, indexer.Indexer.GetOwnOrInheritedGetMethod() ?? throw Logic.Unsupported(node, "an indexer without getter"), node);
                    return new Target(node)
                    {
                        Reference = reference,
                        Arguments = arguments,
                        ArgumentNodes = nodes,
                        Getter = indexer.Indexer.GetOwnOrInheritedGetMethod(),
                        Setter = indexer.Indexer.GetOwnOrInheritedSetMethod(),
                        Type = indexer.Indexer.TypeWithAnnotations,
                    };

                case BoundArrayAccess { Indices: [var index] } array:
                    var values = EvaluateAll([array.Expression, index]);
                    return new Target(node)
                    {
                        Reference = keep(checkNotNull(array.Expression, values[0])),
                        Index = keep(values[1]),
                        ArrayType = (ArrayTypeSymbol)array.Expression.Type!,
                        Type = ((ArrayTypeSymbol)array.Expression.Type!).ElementTypeWithAnnotations,
                    };

                default:
                    throw Logic.Unsupported(node, "this assignment");
            }

            Expr keep(Expr value) => isStable ? value : Snapshot(value);

            Target createElement(BoundExpression span, TypeSymbol spanType, BoundExpression index, bool isFromEnd)
            {
                var values = EvaluateAll([span, index]);
                return new Target(node)
                {
                    Reference = keep(values[0]),
                    Index = keep(isFromEnd ? Logic.SpanLength(values[0]) - values[1] : values[1]),
                    ArrayType = Logic.GetSpanArrayType(spanType),
                    Type = Logic.GetSpanElementType(spanType),
                };
            }

            Expr evaluateReceiver(BoundExpression receiver) => keep(checkNotNull(receiver, Evaluate(receiver)));

            Expr checkNotNull(BoundExpression receiver, Expr value)
            {
                CheckNotNull(receiver, WithValue(receiver, value), CurrentContext);
                return value;
            }
        }

        private Expr Read(Target target, BoundExpression node)
        {
            if (target.Variable is { } variable)
                return variable;

            if (target.Index is { } index)
            {
                var (array, position) = Locate(target, index);
                return _logic.ReadElement(s_heap, array, position, target.ArrayType!, target.Node.Syntax);
            }

            if (target.Field is { } field)
                return _logic.ReadField(s_heap, target.Reference!, field, target.Type.Type, target.Node.Syntax);

            if (target.Getter is not { } getter)
                throw Logic.Unsupported(node, "this assignment");

            if (_contracts.IsPure(getter))
            {
                if (RequireContract(node, getter))
                    CheckCall(node, _contracts.GetEffectiveContract(getter), target.Reference, target.Arguments, target.ArgumentNodes, CurrentScope, CurrentContext);

                return _logic.Call(node.Syntax, getter, target.Reference, target.Arguments, CurrentScope);
            }

            return EmitCall(node, getter, target.Reference, target.Arguments, target.ArgumentNodes, [])!;
        }

        /// <summary>The array that contains an element, and its index in it.</summary>
        private (Expr Array, Expr Index) Locate(Target target, Expr index)
        {
            var reference = target.Reference!;
            bool isSpan = reference.Sort == Logic.Span;
            CheckIndex(target.Node, index, isSpan ? Logic.SpanLength(reference) : Logic.ArrayLength(reference), CurrentContext);
            return isSpan ? (Logic.SpanArray(reference), Logic.SpanStart(reference) + index) : (reference, index);
        }

        /// <param name="node">The assigned expression, or the node that gives the value.</param>
        private void Write(Target target, Expr value, BoundExpression node)
        {
            if (target.Node is BoundDiscardExpression)
                return;

            value = Track(node, value);
            if (target.Setter is not null || target.Getter is not null)
            {
                if (target.Setter is not { } setter)
                    throw Logic.Unsupported(target.Node, "the assignment of a property without setter");

                EmitCall(target.Node, setter, target.Reference, target.Arguments.Add(value), target.ArgumentNodes.Add(node), []);
                return;
            }

            // A variable or a field of the ghost code is a mathematical value.
            bool isGhostVariable = target.Node is BoundLocal { LocalSymbol: var local } && (_isGhost || _contracts.IsDeclaredGhost(local))
                || target.Field is { } ghost && _contracts.IsDeclaredGhost(ghost);
            CheckValue(node, value, target.Type, target.Subset, CurrentScope, new Context(_isGhost && !isGhostVariable));
            if (target.Variable is { } variable)
            {
                Assign(variable, value);
                return;
            }

            Expr field;
            var written = target.Reference!;
            var container = Logic.GetObject(written);
            if (target.Index is { } index)
            {
                (_, var position) = Locate(target, index);
                field = Logic.Element(position);
                if (written.Sort == Logic.Span)
                    written = Logic.CreateSpan(container, position, Expr.Int(1));

                // Gives the solver the facts about the elements of this type of array.
                _logic.ReadElement(s_heap, container, position, target.ArrayType!, target.Node.Syntax);
            }
            else
            {
                field = _logic.GetField(target.Field!, target.Node.Syntax);
            }

            CheckWrite(target.Node, written);
            CheckOwned(node, value, container);
            Assign(s_heap, Logic.Write(s_heap, container, field, value));
            Assume(Logic.IsGood(s_heap));
        }

        private Expr EvaluateAssignment(BoundAssignmentOperator node, bool isUsed)
        {
            var target = EvaluateTarget(node.Left, isStable: !HasEffects(node.Right));
            if (node.Left is BoundParameter { ParameterSymbol: var parameter } && ContractManager.GetNullFlow(parameter) != FlowAnalysisAnnotations.None)
                AdmitNull(node.Right);

            var value = Evaluate(node.Right);
            if (isUsed)
                value = Snapshot(value);

            Write(target, value, node.Right);
            return value;
        }

        private Expr EvaluateCompoundAssignment(BoundCompoundAssignmentOperator node, bool isUsed)
        {
            var target = EvaluateTarget(node.Left, isStable: !HasEffects(node.Right));
            var left = Read(target, node.Left);
            if (HasEffects(node.Right))
                left = Snapshot(left);

            var right = Evaluate(node.Right);
            if (node.LeftConversion is not null)
                left = convert(node.LeftPlaceholder!, node.LeftConversion, left);

            Expr result;
            if (node.Operator.Kind.IsUserDefined() && !_contracts.IsIntrinsic(node.Operator.Method!))
            {
                throw Logic.Unsupported(node, "a compound assignment with a user-defined operator");
            }
            else
            {
                CheckOperator(node, node.Operator.Kind, left, right, node.Operator.ReturnType, CurrentScope, CurrentContext);
                result = _logic.ApplyBinary(node, node.Operator.Kind, left, right, node.Operator.LeftType, node.Operator.ReturnType, CurrentScope.IsCompiled);
            }

            if (node.FinalConversion is not null)
                result = convert(node.FinalPlaceholder!, node.FinalConversion, result);

            if (isUsed)
                result = Snapshot(result);

            Write(target, result, node);
            return result;

            Expr convert(BoundValuePlaceholder placeholder, BoundExpression conversion, Expr value)
            {
                var scope = WithValue(placeholder, value);
                CheckWellFormed(conversion, scope, CurrentContext);
                return _logic.Translate(conversion, scope);
            }
        }

        private Expr EvaluateIncrement(BoundIncrementOperator node, bool isUsed)
        {
            if (node.OperatorKind.IsUserDefined() && !(node.MethodOpt is { } method && _contracts.IsIntrinsic(method)))
                throw Logic.Unsupported(node, "this operator");

            var target = EvaluateTarget(node.Operand, isStable: true);
            var value = Read(target, node.Operand);
            var kind = node.OperatorKind.Operator();
            var result = node.OperatorKind.IsLifted() && node.Type.IsNullableType()
                ? _logic.Lift(value, node.Type, v => Increment(node, v, node.Type.GetNullableUnderlyingType(), CurrentContext.Assume(Expr.Not(Expr.Equal(value, _logic.GetNullable(node.Type).None)))))
                : Increment(node, value, node.Type, CurrentContext);

            var used = kind is UnaryOperatorKind.PostfixIncrement or UnaryOperatorKind.PostfixDecrement ? value : result;
            if (isUsed)
                used = Snapshot(used);

            Write(target, result, node);
            return used;
        }

        private Expr Increment(BoundIncrementOperator node, Expr value, TypeSymbol type, Context context)
        {
            if (value.Sort == Logic.Floating)
            {
                var operation = node.OperatorKind.Operator() is UnaryOperatorKind.PostfixIncrement or UnaryOperatorKind.PrefixIncrement ? BinaryOperatorKind.Addition : BinaryOperatorKind.Subtraction;
                return Logic.GetFloatingResult(operation, value, _logic.GetFloating(1, type), type)!;
            }

            if (value.Sort != Sort.Int && value.Sort != Sort.Real)
                throw Logic.Unsupported(node, "this operator");

            var one = value.Sort == Sort.Int ? Expr.Int(1) : _logic.GetDecimal(1);
            var result = node.OperatorKind.Operator() is UnaryOperatorKind.PostfixIncrement or UnaryOperatorKind.PrefixIncrement ? value + one : value - one;
            if (value.Sort == Sort.Real)
            {
                CheckDecimal(node, result, type, CurrentScope, context);
                if (CurrentScope.IsCompiled)
                    result = Logic.Round(result);
            }
            else
            {
                CheckOverflow(node, result, type, context);
                if (Logic.IsUnchecked(node.Syntax))
                    result = Logic.Wrap(result, type);
            }

            return result;
        }

        private Expr EvaluateCoalescingAssignment(BoundNullCoalescingAssignmentOperator node)
        {
            var target = EvaluateTarget(node.LeftOperand, isStable: false);
            var value = Snapshot(Read(target, node.LeftOperand));
            var type = node.LeftOperand.Type!;

            // "x ??= 1" has the type int when x is an int?.
            bool hasContent = type.IsNullableType() && !node.Type!.IsNullableType();
            return Choose(
                Expr.Equal(value, _logic.GetNull(type) ?? throw Logic.Unsupported(node, "this assignment")), _logic.GetSort(node.Type!, node.Syntax),
                () =>
                {
                    var result = Snapshot(Evaluate(node.RightOperand));
                    Write(target, hasContent ? Expr.Apply(_logic.GetNullable(type).Some, value.Sort, result) : result, node.RightOperand);
                    return result;
                },
                () => hasContent ? _logic.GetNullableValue(value, type) : value);
        }

        private Expr EvaluateDeconstruction(BoundDeconstructionAssignmentOperator node)
        {
            var targets = new List<Target>();
            foreach (var argument in node.Left.Arguments)
                targets.Add(argument is BoundTupleExpression ? throw Logic.Unsupported(argument, "a nested deconstruction") : EvaluateTarget(argument, isStable: false));

            var source = node.Right.Operand;
            ImmutableArray<Expr> values;
            ImmutableArray<BoundExpression> nodes;
            if (source is BoundTupleExpression tuple)
            {
                nodes = tuple.Arguments;
                values = EvaluateAll(nodes);
            }
            else
            {
                var value = Evaluate(source);
                nodes = [.. targets.Select(_ => source)];
                bool isTuple = node.Right.Conversion.DeconstructionInfo.IsDefault;
                values = _logic.Deconstruct(node, value, source.Type!, isTuple);
                if (isTuple && source.Type!.IsTupleType && node.Right.Conversion.DeconstructConversionInfo is { IsDefault: false } conversions)
                {
                    var types = ((NamedTypeSymbol)source.Type).TupleElementTypesWithAnnotations;
                    values = [.. values.Select((v, i) => _logic.ApplyConversion(conversions[i].conversion, v, types[i].Type, CurrentScope))];
                }

                // A component of a tuple has no node of its own to compare with the type of its target.
                if (source.Type is NamedTypeSymbol { IsTupleType: true } named)
                {
                    var components = named.TupleElementTypesWithAnnotations;
                    for (int i = 0; i < Math.Min(components.Length, targets.Count); i++)
                    {
                        if (targets[i].Node is not BoundDiscardExpression)
                            CheckNullableView(node, CurrentScope.Substitute(components[i].Type), CurrentScope.Substitute(targets[i].Type.Type));
                    }
                }
            }

            values = values.SelectAsArray(v => Snapshot(v));
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Node is not BoundDiscardExpression && values[i].Sort != _logic.GetSort(targets[i].Type.Type, node.Syntax))
                    throw Logic.Unsupported(node, "a conversion in a deconstruction");

                Write(targets[i], values[i], nodes[i]);
            }

            return node.IsUsed ? throw Logic.Unsupported(node, "the value of a deconstruction") : Expr.True;
        }

        #endregion

        #region Creations

        /// <summary>An object that did not exist.</summary>
        private Variable Allocate(TypeSymbol type)
        {
            var result = CreateTemporary("new", Logic.Ref);
            Emit(new Havoc(result));
            Assume(Expr.And(Expr.Not(Expr.Equal(result, Logic.Null)), Expr.Not(Logic.IsAllocated(s_heap, result)), _logic.HasExactType(result, type)));
            return result;
        }

        private void EndAllocation(Variable reference)
        {
            Assign(s_heap, Expr.Apply("heap.allocate", Logic.Heap, s_heap, reference));
            Assume(Logic.IsGood(s_heap));
        }

        private Expr EvaluateCreation(BoundObjectCreationExpression node, MethodSymbol constructor, ImmutableArray<Expr> values)
        {
            if (_isPure)
                Reject(VerificationDiagnostic.WriteInPureMethod, node.Syntax.Location);

            var before = Snapshot(s_heap, "heap");
            var result = Allocate(node.Type);
            EndAllocation(result);
            if (constructor.ContainingType.SpecialType != SpecialType.System_Object)
            {
                var (arguments, nodes, targets) = SortArguments(node.Arguments, values, node.ArgsToParamsOpt, node.ArgumentRefKindsOpt, node.Expanded, constructor, node);
                EmitCall(node, constructor, result, arguments, nodes, targets, before);
            }

            if (node.InitializerExpressionOpt is { } initializer)
            {
                foreach (var item in initializer.Initializers)
                {
                    if (item is not BoundAssignmentOperator { Left: BoundObjectInitializerMember { Arguments.IsEmpty: true, MemberSymbol: { } member } left } assignment)
                        throw Logic.Unsupported(item, "this initializer");

                    var field = member switch { FieldSymbol f => f, PropertySymbol p => _contracts.GetStoredField(p)?.AsMember(p.ContainingType), _ => null };
                    var value = Evaluate(assignment.Right);
                    Write(
                        new Target(left)
                        {
                            Reference = result,
                            Field = field,
                            Setter = field is null ? ((PropertySymbol)member).GetOwnOrInheritedSetMethod() : null,
                            Type = member.GetTypeOrReturnType(),
                            Subset = _contracts.GetSubsetType(member),
                        },
                        value, assignment.Right);
                }
            }

            return result;
        }

        private Expr EvaluateArrayCreation(BoundArrayCreation node)
        {
            if (node is not { Bounds: [var bound], Type: ArrayTypeSymbol { IsSZArray: true } type })
                throw Logic.Unsupported(node, "a multidimensional array");

            if (node.InitializerOpt is { } initializer)
                return CreateArray(node, type, EvaluateAll(initializer.Initializers), initializer.Initializers);

            return CreateArray(node, type, bound, isCleared: true);
        }

        /// <summary>A new array, that nothing else can name. Its elements are unknown: <c>[SkipLocalsInit]</c> does not clear them.</summary>
        private Expr EvaluateStackAlloc(BoundConvertedStackAllocExpression node)
        {
            var type = Logic.GetSpanArrayType(node.Type);
            return _logic.SpanOf(
                node.InitializerOpt is { } initializer
                    ? CreateArray(node, type, EvaluateAll(initializer.Initializers), initializer.Initializers)
                    : CreateArray(node, type, node.Count, isCleared: false));
        }

        private Expr CreateArray(BoundExpression node, ArrayTypeSymbol type, BoundExpression bound, bool isCleared)
        {
            if (_isPure)
                Reject(VerificationDiagnostic.WriteInPureMethod, node.Syntax.Location);

            var length = Snapshot(Evaluate(bound));
            Check(Expr.Int(0) <= length, VerificationDiagnostic.OverflowPossible, node, CurrentContext, "an array length");
            // The elements start with the default value, which contains null or the empty value of a union when the element is a tuple of one.
            if (Logic.HasExcludedDefault(type.ElementTypeWithAnnotations))
                Check(length <= Expr.Int(0), VerificationDiagnostic.NonNullArrayNotInitialized, node, CurrentContext);

            var result = Allocate(type);
            Assume(Expr.Equal(Logic.ArrayLength(result), length));
            if (isCleared)
            {
                var index = _logic.CreateBoundVariable("i", Sort.Int);
                var element = _logic.ReadElement(s_heap, result, index, type, node.Syntax);
                Assume(Expr.ForAll([index], Expr.Equal(element, _logic.GetDefaultValue(type.ElementType, node.Syntax)), [element]));
            }

            EndAllocation(result);
            return result;
        }

        private Expr CreateArray(BoundExpression node, ArrayTypeSymbol type, ImmutableArray<Expr> values, ImmutableArray<BoundExpression> nodes)
        {
            if (_isPure)
                Reject(VerificationDiagnostic.WriteInPureMethod, node.Syntax.Location);

            for (int i = 0; i < values.Length; i++)
                CheckValue(nodes[i], values[i], type.ElementTypeWithAnnotations, subset: null, CurrentScope, CurrentContext);

            values = values.SelectAsArray(v => Snapshot(v));
            var result = Allocate(type);
            Assume(Expr.Equal(Logic.ArrayLength(result), Expr.Int(values.Length)));
            EndAllocation(result);
            for (int i = 0; i < values.Length; i++)
                Assume(Expr.Equal(_logic.ReadElement(s_heap, result, Expr.Int(i), type, node.Syntax), values[i]));

            return result;
        }

        #endregion

        private Expr EvaluateSwitch(BoundSwitchExpression node)
        {
            var value = Snapshot(Evaluate(node.Expression));
            var result = CreateTemporary("choice", _logic.GetSort(node.Type!, node.Syntax));
            var end = CreateBlock("choice");
            foreach (var arm in node.SwitchArms)
            {
                var next = CreateBlock("case");
                EnterCase(value, node.Expression.Type!, arm.Pattern, arm.WhenClause, next);
                Assign(result, Evaluate(arm.Value));
                _block.Successors.Add(end);
                StartBlock(next);
            }

            Check(Expr.False, VerificationDiagnostic.MatchNotExhaustive, node, CurrentContext);
            EndPath();
            StartBlock(end);
            return result;
        }

        /// <summary>Continues in the case when its pattern matches. The execution goes to <paramref name="next"/> otherwise.</summary>
        private void EnterCase(Expr value, TypeSymbol type, BoundPattern pattern, BoundExpression? when, Block next)
        {
            var match = _logic.Match(value, type, pattern, CurrentScope);
            var origin = _block;
            MoveTo(CreateBlock("case"));
            Assume(match);
            var locals = PatternVariableCollector.Collect(pattern);
            foreach (var local in locals)
            {
                if (_logic.TakePatternVariable(local) is { } part)
                {
                    Assign(_logic.GetLocal(local, CurrentScope), part);
                    AddLocal(local);
                }
            }

            var mismatch = CreateBlock("mismatch");
            origin.Successors.Add(mismatch);
            if (when is not null)
            {
                var condition = Evaluate(when);
                var rejected = _block;
                var accepted = CreateBlock("case");
                rejected.Successors.Add(accepted);
                var refused = CreateBlock("mismatch");
                rejected.Successors.Add(refused);
                StartBlock(refused);
                Assume(Expr.Not(condition));
                _block.Successors.Add(next);
                StartBlock(accepted);
                Assume(condition);
            }

            var current = _block;
            StartBlock(mismatch);
            Assume(Expr.Not(match));
            _block.Successors.Add(next);
            _block = current;
        }
    }
}
