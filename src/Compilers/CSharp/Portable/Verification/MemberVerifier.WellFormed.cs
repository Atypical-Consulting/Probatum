// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Roslyn.Utilities;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // What must be true for an expression without effect to have a value.
    internal sealed partial class MemberVerifier
    {
        /// <summary>The lambdas that are arguments of a <c>pure</c> parameter. The other ones are not supported.</summary>
        private readonly HashSet<BoundNode> _pureLambdas = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The values that go to a location that admits null because of a nullable flow attribute, whose <c>!</c> has nothing to prove:
        /// what the location receives is never assumed not null.
        /// </summary>
        private readonly HashSet<BoundExpression> _admitsNull = new(ReferenceEqualityComparer.Instance);

        private void AdmitNull(BoundExpression node)
        {
            _admitsNull.Add(node);
            while (node is BoundConversion conversion)
                _admitsNull.Add(node = conversion.Operand);
        }

        private void CheckWellFormed(ImmutableArray<BoundExpression> nodes, Scope scope, Context context)
        {
            foreach (var node in nodes)
                CheckWellFormed(node, scope, context);
        }

        private void CheckWellFormed(BoundExpression node, Scope scope, Context context)
        {
            if (scope.Values?.ContainsKey(node) == true)
                return;

            Logic.ThrowIfErroneous(node);
            CheckOperation(node, scope, context);
            if (node.IsSuppressed && node.Type is not null && node.Syntax.Parent is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression }
                && !_admitsNull.Contains(node) && _logic.GetExcluded(scope.Substitute(node.Type)) is { } none)
            {
                Check(Expr.Not(Expr.Equal(_logic.Translate(node, scope), none)), VerificationDiagnostic.NullForgivingUnproven, node, context);
            }
        }

        private void CheckOperation(BoundExpression node, Scope scope, Context context)
        {
            if (node.ConstantValueOpt is { IsBad: false })
                return;

            CheckBranchViews(node, scope);
            switch (node)
            {
                case BoundBinaryOperator { OperatorKind: var kind } binary when kind.IsLogical():
                    CheckWellFormed(binary.Left, scope, context);
                    var left = _logic.Translate(binary.Left, scope);
                    CheckWellFormed(binary.Right, scope, context.Assume(kind.Operator() == BinaryOperatorKind.And ? left : Expr.Not(left)));
                    return;

                case BoundConditionalOperator conditional:
                    CheckWellFormed(conditional.Condition, scope, context);
                    var condition = _logic.Translate(conditional.Condition, scope);
                    CheckWellFormed(conditional.Consequence, scope, context.Assume(condition));
                    CheckWellFormed(conditional.Alternative, scope, context.Assume(Expr.Not(condition)));
                    return;

                case BoundNullCoalescingOperator coalescing:
                    CheckWellFormed(coalescing.LeftOperand, scope, context);
                    CheckWellFormed(coalescing.RightOperand, scope, context.Assume(IsNull(coalescing.LeftOperand, scope)));
                    return;

                case BoundConditionalAccess access:
                    CheckWellFormed(access.Receiver, scope, context);
                    CheckWellFormed(access.AccessExpression, _logic.BindConditionalReceiver(access, scope), context.Assume(Expr.Not(IsNull(access.Receiver, scope))));
                    return;

                case BoundSwitchExpression switchExpression:
                    CheckSwitch(switchExpression, scope, context);
                    return;

                case BoundContractExpression { Content: var content }:
                    CheckContent(node, content, scope, context);
                    return;

                case BoundConversion { Conversion.Kind: ConversionKind.AnonymousFunction, Operand: BoundLambda lambda }:
                    if (!_pureLambdas.Contains(node))
                        throw Logic.Unsupported(node, "a lambda that is not the argument of a 'pure' parameter");

                    CheckLambda(lambda, scope, context);
                    return;
            }

            CheckWellFormed(GetOperands(node), scope, context);
            switch (node)
            {
                case BoundFieldAccess { FieldSymbol.IsStatic: false, ReceiverOpt: { } receiver } field:
                    CheckNotNull(receiver, scope, context);
                    if (!field.FieldSymbol.ContainingType.IsTupleType)
                        CheckRead(node, _logic.Translate(receiver, scope), context);

                    break;

                case BoundPropertyAccess { PropertySymbol: var property, ReceiverOpt: var receiver }:
                    if (receiver is { Type: not null } && !property.IsStatic)
                    {
                        CheckNotNull(receiver, scope, context);
                        if (receiver.Type.IsNullableType() && property.Name == "Value")
                            CheckConversion(node, isExplicit: true, _logic.Translate(receiver, scope), scope.Substitute(receiver.Type), scope.Substitute(node.Type!), context);

                        if (_contracts.GetStoredField(property) is not null && _logic.GetSort(scope.Substitute(receiver.Type)) == Logic.Ref)
                        {
                            CheckRead(node, _logic.Translate(receiver, scope), context);
                            return;
                        }
                    }

                    if (!_contracts.IsIntrinsic(property) && !_contracts.IsDatatypeMember(property.GetOwnOrInheritedGetMethod()!))
                        CheckPureCall(node, property.GetOwnOrInheritedGetMethod()!, receiver, [], scope, context);

                    break;

                case BoundIndexerAccess indexer:
                    CheckNotNull(indexer.ReceiverOpt!, scope, context);
                    CheckIndexer(indexer, scope, context);
                    break;

                case BoundArrayAccess array:
                    CheckNotNull(array.Expression, scope, context);
                    if (array.Indices is not [var position])
                        throw Logic.Unsupported(node, "a multidimensional array");

                    var reference = _logic.Translate(array.Expression, scope);
                    var index = _logic.Translate(position, scope);
                    CheckIndex(node, index, Logic.ArrayLength(reference), context);
                    CheckRead(node, reference, context);
                    break;

                case BoundArrayLength length:
                    CheckNotNull(length.Expression, scope, context);
                    break;

                case BoundImplicitIndexerAccess { Argument: not BoundRangeExpression } access:
                    var span = _logic.Translate(access.Receiver, scope);
                    CheckSpanElement(node, span, _logic.GetIndex(access.Argument, span, scope), context);
                    break;

                case BoundImplicitIndexerAccess:
                    CheckPart(node, scope, context);
                    break;

                case BoundCall call:
                    if (call.Method.MethodKind == MethodKind.DelegateInvoke)
                    {
                        CheckNotNull(call.ReceiverOpt!, scope, context);
                    }
                    else if (ContractManager.IsPreludeType(call.Method.ContainingType, "ContractFunctions"))
                    {
                        // The functions of the specifications are total.
                    }
                    else if (_contracts.IsIntrinsic(call.Method))
                    {
                        // The tests of the floating-point values are total too.
                        CheckPart(node, scope, context);
                    }
                    else
                    {
                        if (GetInstance(call) is { } instance)
                            CheckNotNull(instance, scope, context);

                        CheckPureCall(node, call.Method, GetInstance(call), Logic.GetArguments(call), scope, context);
                    }

                    break;

                case BoundObjectCreationExpression { Type: var type } when _contracts.IsDatatype(type):
                    var creation = (BoundObjectCreationExpression)node;
                    var constructor = scope.Substitute(creation.Constructor);
                    var arguments = Logic.GetArguments(creation.Arguments, creation.ArgsToParamsOpt, creation.Expanded, constructor.Parameters, node);
                    for (int i = 0; i < arguments.Length; i++)
                        CheckArgument(arguments[i], _logic.Translate(arguments[i], scope), constructor.Parameters[i], constructor, context);

                    break;

                // The union that a nullable value contains is not empty.
                case BoundObjectCreationExpression { Type: var type, Arguments: [{ Type: { } contentType } content] } when type.IsNullableType() && Logic.IsUnion(scope.Substitute(contentType)):
                    CheckValue(content, _logic.Translate(content, scope), TypeWithAnnotations.Create(scope.Substitute(contentType)), subset: null, scope, context);
                    break;

                case BoundObjectCreationExpression:
                    CheckPart(node, scope, context);
                    break;

                case BoundUnaryOperator unary:
                    if (unary.MethodOpt is { } unaryMethod && !_contracts.IsIntrinsic(unaryMethod))
                        CheckPureCall(node, unaryMethod, null, [unary.Operand], scope, context);
                    else if (unary.OperatorKind.Operator() == UnaryOperatorKind.UnaryMinus)
                        CheckNegation(node, _logic.Translate(unary.Operand, scope), scope.Substitute(unary.Type), context);

                    break;

                case BoundBinaryOperator binary:
                    if (binary.BinaryOperatorMethod is { } binaryMethod && binary.OperatorKind.IsUserDefined() && !_contracts.IsIntrinsic(binaryMethod) && !_contracts.IsDatatypeMember(binaryMethod))
                        CheckPureCall(node, binaryMethod, null, [binary.Left, binary.Right], scope, context);
                    else if (!context.IsGhost && binary.OperatorKind.IsUserDefined() && _contracts.IsDatatype(scope.Substitute(binary.Left.Type!)) && !_contracts.HasStructuralEquality(scope.Substitute(binary.Left.Type!)))
                        throw Logic.Unsupported(node, "an equality that depends on the method 'Equals' of a component");
                    else
                        CheckOperator(node, binary.OperatorKind, _logic.Translate(binary.Left, scope), _logic.Translate(binary.Right, scope), binary.Type, scope, context);

                    break;

                case BoundConversion conversion when conversion.Operand.Type is { } source:
                    CheckConversion(conversion, conversion.Conversion.IsExplicit, _logic.Translate(conversion.Operand, scope), scope.Substitute(source), scope.Substitute(conversion.Type), context);
                    break;

                case BoundWithExpression with:
                    CheckNotNull(with.Receiver, scope, context);
                    break;
            }

            // The variables of a pattern must be known by what follows, and the translation finds the constructs without value.
            _logic.Translate(node, scope);
        }

        /// <summary>The operands that are always evaluated, in order.</summary>
        private ImmutableArray<BoundExpression> GetOperands(BoundExpression node)
        {
            Logic.ThrowIfUnionMember(node);
            switch (node)
            {
                case BoundLocal or BoundParameter or BoundThisReference or BoundBaseReference or BoundLiteral or BoundDefaultExpression or BoundDefaultLiteral or BoundConditionalReceiver
                    or BoundTypeExpression or BoundDiscardExpression or BoundValuePlaceholderBase:
                    return [];

                case BoundFieldAccess { FieldSymbol.IsStatic: var isStatic, ReceiverOpt: var receiver }:
                    return isStatic || receiver is null ? [] : [receiver];

                case BoundPropertyAccess { PropertySymbol.IsStatic: var isStatic, ReceiverOpt: var receiver }:
                    return isStatic || receiver is null ? [] : [receiver];

                case BoundIndexerAccess indexer:
                    return [indexer.ReceiverOpt!, .. indexer.Arguments];

                case BoundArrayAccess array:
                    return [array.Expression, .. array.Indices];

                case BoundArrayLength length:
                    return [length.Expression];

                case BoundImplicitIndexerAccess access when Logic.IsSpan(access.Receiver.Type):
                    var indexes = access.Argument is BoundRangeExpression range ? new[] { range.LeftOperandOpt, range.RightOperandOpt } : [access.Argument];
                    return [access.Receiver, .. indexes.OfType<BoundExpression>().Select(i => Logic.GetIndexOperand(i).Operand)];

                case BoundCall call:
                    for (int i = 0; i < call.Arguments.Length; i++)
                    {
                        if (_contracts.IsPure(call.Method.Parameters[call.ArgsToParamsOpt.IsDefault ? Math.Min(i, call.Method.ParameterCount - 1) : call.ArgsToParamsOpt[i]]))
                            _pureLambdas.Add(call.Arguments[i]);
                    }

                    return GetInstance(call) is { } instance ? [instance, .. call.Arguments] : call.Arguments;

                case BoundObjectCreationExpression creation:
                    return creation.Arguments;

                case BoundUnaryOperator unary:
                    return [unary.Operand];

                case BoundBinaryOperator binary:
                    return [binary.Left, binary.Right];

                case BoundTupleBinaryOperator comparison:
                    return
                    [
                        .. comparison.Left is BoundTupleExpression left ? left.Arguments : [comparison.Left],
                        .. comparison.Right is BoundTupleExpression right ? right.Arguments : [comparison.Right],
                    ];

                case BoundConversion conversion:
                    return [conversion.Operand];

                case BoundIsPatternExpression pattern:
                    return [pattern.Expression];

                case BoundIsOperator isOperator:
                    return [isOperator.Operand];

                case BoundAsOperator asOperator:
                    return [asOperator.Operand];

                case BoundTupleExpression tuple:
                    return tuple.Arguments;

                case BoundCollectionExpression collection:
                    return collection.Elements.SelectAsArray(e => e is BoundCollectionExpressionSpreadElement spread ? spread.Expression : (BoundExpression)e);

                case BoundWithExpression with:
                    return [with.Receiver, .. with.InitializerExpression.Initializers.Select(i => i is BoundAssignmentOperator assignment ? assignment.Right : throw Logic.Unsupported(i, "this initializer"))];

                default:
                    throw Logic.Unsupported(node, $"the construct '{node.Kind}'");
            }
        }

        private static BoundExpression? GetInstance(BoundCall call)
            => call.Method.IsStatic || call.ReceiverOpt is null or BoundTypeExpression ? null : call.ReceiverOpt;

        private Expr IsNull(BoundExpression node, Scope scope)
            => Expr.Equal(_logic.Translate(node, scope), _logic.GetNull(scope.Substitute(node.Type!)) ?? throw Logic.Unsupported(node, "this test"));

        private void CheckNotNull(BoundExpression node, Scope scope, Context context)
        {
            if (node is BoundThisReference or BoundBaseReference || node.Type is null)
                return;

            // The value that a type argument excludes is the null of the runtime only when the constraints exclude null from every
            // type argument (CheckTypeArguments): a 'string?' argument excludes nothing, and can be null.
            if (scope.Substitute(node.Type) is TypeParameterSymbol { IsValueType: false } parameter)
            {
                if (parameter.IsNotNullable != true)
                    throw Logic.Unsupported(node, "the dereference of a value of a type parameter that can be null");

                Check(Expr.Not(Expr.Equal(_logic.Translate(node, scope), _logic.GetExcluded(parameter)!)), VerificationDiagnostic.NullDereference, node, context);
                return;
            }

            if (_logic.GetNull(scope.Substitute(node.Type)) is not { } none)
                return;

            // "HasValue" accepts the absence of a value, and "Value" checks it.
            if (node.Type.IsNullableType())
                return;

            Check(Expr.Not(Expr.Equal(_logic.Translate(node, scope), none)), VerificationDiagnostic.NullDereference, node, context);
        }

        private void CheckIndex(BoundExpression node, Expr index, Expr length, Context context)
            => Check(Expr.And(Expr.Int(0) <= index, index < length), VerificationDiagnostic.IndexOutOfRange, node, context);

        private void CheckSpanElement(BoundExpression node, Expr span, Expr index, Context context)
        {
            CheckIndex(node, index, Logic.SpanLength(span), context);
            CheckRead(node, Logic.Slice(span, index, Expr.Int(1)), context);
        }

        /// <summary>The bounds of a slice are the ones of a part of the span or of the array.</summary>
        private void CheckPart(BoundExpression node, Scope scope, Context context)
        {
            if (_logic.GetPart(node, scope) is { } part)
                Check(part.IsValid, VerificationDiagnostic.IndexOutOfRange, node, context);
        }

        private void CheckIndexer(BoundIndexerAccess node, Scope scope, Context context)
        {
            var type = scope.Substitute(node.ReceiverOpt!.Type!);
            var receiver = _logic.Translate(node.ReceiverOpt, scope);
            if (receiver.Sort == Logic.Span)
            {
                CheckSpanElement(node, receiver, _logic.Translate(node.Arguments[0], scope), context);
                return;
            }

            switch (ContractManager.GetGhostCollection(type))
            {
                case GhostCollectionKind.Sequence:
                    CheckIndex(node, _logic.Translate(node.Arguments[0], scope), Logic.SequenceLength(receiver), context);
                    return;

                case GhostCollectionKind.Map:
                    Check(Logic.IsIn(_logic.Translate(node.Arguments[0], scope), receiver), VerificationDiagnostic.KeyNotInMap, node, context);
                    return;

                case GhostCollectionKind.Multiset:
                    return;
            }

            if (type.SpecialType == SpecialType.System_String)
            {
                CheckIndex(node, _logic.Translate(node.Arguments[0], scope), Logic.StringLength(receiver), context);
                return;
            }

            var arguments = Logic.GetArguments(node.Arguments, node.ArgsToParamsOpt, node.Expanded, node.Indexer.Parameters, node);
            CheckPureCall(node, node.Indexer.GetOwnOrInheritedGetMethod()!, node.ReceiverOpt, arguments, scope, context);
        }

        private void CheckNegation(BoundExpression node, Expr operand, TypeSymbol type, Context context)
        {
            if (type.IsNullableType())
                CheckNegation(node, _logic.GetNullableValue(operand, type), type.GetNullableUnderlyingType(), context.Assume(Expr.Not(Expr.Equal(operand, _logic.GetNullable(type).None))));
            else if (Logic.GetRange(type) is not null)
                CheckOverflow(node, Expr.Int(0) - operand, type, context);
        }

        /// <summary>An operation between numbers, whose operands are evaluated.</summary>
        private void CheckOperator(BoundExpression node, BinaryOperatorKind kind, Expr left, Expr right, TypeSymbol type, Scope scope, Context context)
        {
            // Nothing is computed when an operand is null.
            if (kind.IsLifted() && type.IsNullableType() && left.Sort == right.Sort && left.Sort == _logic.GetSort(type))
            {
                var none = _logic.GetNullable(type).None;
                CheckOperator(
                    node, kind & ~BinaryOperatorKind.Lifted, _logic.GetNullableValue(left, type), _logic.GetNullableValue(right, type), type.GetNullableUnderlyingType(), scope,
                    context.Assume(Expr.And(Expr.Not(Expr.Equal(left, none)), Expr.Not(Expr.Equal(right, none)))));
                return;
            }

            if (left.Sort == Sort.Real && Logic.GetDecimalResult(kind, left, right) is { } exact)
            {
                if (kind.Operator() is BinaryOperatorKind.Division or BinaryOperatorKind.Remainder)
                    Check(Expr.Not(Expr.Equal(right, Expr.Real(0m))), VerificationDiagnostic.DivisionByZero, node, context);

                CheckDecimal(node, exact, type, scope, context);
                return;
            }

            if (left.Sort == Logic.Floating && right.Sort == Logic.Floating)
            {
                // The result would be an infinity or NaN, and the sign of zero, which the logic does not know, would decide.
                if (kind.Operator() == BinaryOperatorKind.Division)
                    Check(Expr.Not(Logic.AreEqualNumbers(right, _logic.GetFloating(0, type))), VerificationDiagnostic.DivisionByZero, node, context);

                return;
            }

            if (left.Sort != Sort.Int || right.Sort != Sort.Int)
                return;

            switch (kind.Operator())
            {
                case BinaryOperatorKind.Division or BinaryOperatorKind.Remainder:
                    Check(Expr.Not(Expr.Equal(right, Expr.Int(0))), VerificationDiagnostic.DivisionByZero, node, context);

                    // MinValue / -1 fails at run time, even when the context is unchecked, and so does the remainder.
                    if (!context.IsGhost && Logic.GetRange(type) is { Low.IsZero: false } range)
                    {
                        Check(
                            Expr.Not(Expr.And(Expr.Equal(left, Expr.Int(range.Low)), Expr.Equal(right, Expr.Int(-1)))),
                            VerificationDiagnostic.OverflowPossible, node, context, type);
                    }

                    break;

                case BinaryOperatorKind.Addition:
                    CheckOverflow(node, left + right, type, context);
                    break;

                case BinaryOperatorKind.Subtraction:
                    CheckOverflow(node, left - right, type, context);
                    break;

                case BinaryOperatorKind.Multiplication:
                    CheckOverflow(node, left * right, type, context);
                    break;
            }
        }

        /// <summary>
        /// An operator of <c>decimal</c> fails out of the range of the type, whatever the context is. A guard runs a clause, which is
        /// mathematics: the two only agree when nothing is rounded.
        /// </summary>
        private void CheckDecimal(BoundExpression node, Expr exact, TypeSymbol type, Scope scope, Context context)
        {
            if (!context.IsGhost)
                Check(scope.IsCompiled ? Logic.IsInDecimalRange(exact) : Logic.IsDecimal(exact), VerificationDiagnostic.OverflowPossible, node, context, type);
        }

        private void CheckOverflow(BoundExpression node, Expr result, TypeSymbol type, Context context)
        {
            if (!context.IsGhost && Logic.GetRange(type) is { } range && !Logic.IsUnchecked(node.Syntax))
                Check(Logic.InRange(result, range), VerificationDiagnostic.OverflowPossible, node, context, type);
        }

        private void CheckConversion(BoundNode node, bool isExplicit, Expr operand, TypeSymbol source, TypeSymbol target, Context context)
        {
            CheckNullableView(node, source, target);

            // The content of a nullable value is converted like any other value.
            if (source.IsNullableType())
            {
                var hasValue = Expr.Not(Expr.Equal(operand, _logic.GetNullable(source).None));
                if (!target.IsNullableType())
                    Check(hasValue, VerificationDiagnostic.NullDereference, node, context);

                CheckConversion(node, isExplicit, _logic.GetNullableValue(operand, source), source.GetNullableUnderlyingType(), target.IsNullableType() ? target.GetNullableUnderlyingType() : target, context.Assume(hasValue));
                return;
            }

            if (target.IsNullableType())
            {
                // The union that a nullable value contains is not empty, like the one of a variable.
                if (Logic.IsUnion(source))
                    Check(Expr.Not(Expr.Equal(operand, _logic.GetNull(source)!)), VerificationDiagnostic.NullForgivingUnproven, node, context);

                CheckConversion(node, isExplicit, operand, source, target.GetNullableUnderlyingType(), context);
                return;
            }

            if (source.IsTupleType && target.IsTupleType)
            {
                foreach (var ((value, from), to) in _logic.GetTupleComponents(operand, source).Zip(((NamedTypeSymbol)target).TupleElementTypesWithAnnotations, (c, t) => (c, t.Type)))
                    CheckConversion(node, isExplicit, value, from, to, context);

                return;
            }

            // This conversion fails out of the range of the type, whatever the context is.
            if (source.SpecialType == SpecialType.System_Decimal && Logic.GetRange(target) is { } range)
            {
                Check(Logic.InRange(Logic.Truncate(operand), range), VerificationDiagnostic.OverflowPossible, node, context, target);
                return;
            }

            // The machine gives an unspecified value out of the range of the type.
            if (Logic.IsFloating(source) && Logic.GetRange(target) is { } integers)
            {
                Check(Expr.And(Logic.IsFinite(operand), Logic.InRange(Logic.TruncateFloating(operand), integers)), VerificationDiagnostic.OverflowPossible, node, context, target);
                return;
            }

            if (Logic.IsTruncating(source, target) && !Logic.IsUnchecked(node.Syntax))
            {
                Check(Logic.InRange(operand, Logic.GetRange(target)!.Value), VerificationDiagnostic.OverflowPossible, node, context, target);
                return;
            }

            if (source.Equals(_contracts.IntegerType) && target.SpecialType == SpecialType.System_Decimal)
            {
                Check(Logic.IsInDecimalRange(Logic.ToDecimal(operand)), VerificationDiagnostic.OverflowPossible, node, context, target);
                return;
            }

            if (Logic.IsReference(source) && Logic.IsReference(target) && !source.Equals(target, TypeCompareKind.AllIgnoreOptions))
            {
                // The elements of an array that is seen with another type would have another type.
                if (source is ArrayTypeSymbol && target is ArrayTypeSymbol)
                    throw Logic.Unsupported(node, "the covariance of the arrays");

                if (isExplicit)
                {
                    var none = _logic.GetNull(source)!;
                    Check(
                        Expr.Or(Expr.Equal(operand, none), _logic.IsOfType(operand, source, target, node.Syntax)),
                        VerificationDiagnostic.UndeclaredException, node, context, "System.InvalidCastException");
                }
            }
        }

        private void CheckSwitch(BoundSwitchExpression node, Scope scope, Context context)
        {
            CheckWellFormed(node.Expression, scope, context);
            var value = _logic.Translate(node.Expression, scope);
            var type = scope.Substitute(node.Expression.Type!);
            var matches = new List<Expr>();
            foreach (var arm in node.SwitchArms)
            {
                var match = _logic.Match(value, type, arm.Pattern, scope);
                if (arm.WhenClause is not null)
                {
                    CheckWellFormed(arm.WhenClause, scope, context.Assume(match));
                    match = Expr.And(match, _logic.Translate(arm.WhenClause, scope));
                }

                CheckWellFormed(arm.Value, scope, context.Assume(match));
                matches.Add(match);
                context = context.Assume(Expr.Not(match));
            }

            Check(Expr.False, VerificationDiagnostic.MatchNotExhaustive, node, context);
        }

        private void CheckContent(BoundExpression node, ContractContent content, Scope scope, Context context)
        {
            switch (content)
            {
                case QuantifierContent quantifier:
                    foreach (var variable in quantifier.Variables)
                    {
                        (scope, context) = CheckVariable(variable, scope, context, out var isEmpty);
                        if (quantifier.Kind is SyntaxKind.MinExpression or SyntaxKind.MaxExpression)
                            Check(Expr.Not(isEmpty), VerificationDiagnostic.EmptyRangeInMinMax, node, context with { Layers = context.Layers.RemoveAt(context.Layers.Length - 1) }, quantifier.Kind == SyntaxKind.MinExpression ? "min" : "max");
                    }

                    CheckWellFormed(quantifier.Body, scope, context);
                    break;

                case OldContent old:
                    CheckWellFormed(old.Expression, Logic.GetOldScope(old, scope), context);
                    break;

                case SliceContent slice:
                    CheckWellFormed(slice.Receiver, scope, context);
                    CheckNotNull(slice.Receiver, scope, context);
                    var sequence = _logic.ToSequence(slice.Receiver, _logic.Translate(slice.Receiver, scope), scope);
                    if (slice.Receiver.Type is ArrayTypeSymbol || Logic.IsSpan(slice.Receiver.Type))
                        CheckRead(slice.Receiver, _logic.Translate(slice.Receiver, scope), context);

                    var start = Expr.Int(0);
                    if (slice.Start is not null)
                    {
                        CheckWellFormed(slice.Start, scope, context);
                        start = _logic.Translate(slice.Start, scope);
                    }

                    var end = Logic.SequenceLength(sequence);
                    if (slice.End is not null)
                    {
                        CheckWellFormed(slice.End, scope, context);
                        end = _logic.Translate(slice.End, scope);
                    }

                    if (slice.Start is not null || slice.End is not null)
                        Check(Expr.And(Expr.Int(0) <= start, start <= end, end <= Logic.SequenceLength(sequence)), VerificationDiagnostic.IndexOutOfRange, node, context);

                    break;

                default:
                    foreach (var child in content.GetChildren())
                        CheckWellFormed((BoundExpression)child, scope, context);

                    break;
            }
        }

        private (Scope, Context) CheckVariable(BoundQuantifierVariable variable, Scope scope, Context context, out Expr isEmpty)
        {
            isEmpty = Expr.False;
            foreach (var bound in new[] { variable.Start, variable.End, variable.Collection })
            {
                if (bound is not null)
                    CheckWellFormed(bound, scope, context);
            }

            if (variable.End is not null)
                isEmpty = _logic.Translate(variable.End, scope) <= (variable.Start is null ? Expr.Int(0) : _logic.Translate(variable.Start, scope));

            if (variable.Collection is { Type: ArrayTypeSymbol } array)
            {
                CheckNotNull(array, scope, context);
                CheckRead(array, _logic.Translate(array, scope), context);
            }

            var (inner, variables, guards) = _logic.BindVariables([variable], scope);
            return (inner, context.Bind(variables, Expr.And(guards)));
        }

        /// <summary>A lambda must have a value for every argument, in every state.</summary>
        private void CheckLambda(BoundLambda node, Scope scope, Context context)
        {
            if (Logic.GetLambdaBody(node) is not { } body)
                throw Logic.Unsupported(node, "a lambda that is not a simple expression");

            if (HasEffects(body))
            {
                Reject(VerificationDiagnostic.LambdaNotPure, body.Syntax.Location, "it has an effect");
                return;
            }

            var heap = _logic.CreateBoundVariable("h", Logic.Heap);
            var variables = node.Symbol.Parameters.SelectAsArray(p => _logic.CreateBoundVariable(p.Name, _logic.GetSort(scope.Substitute(p.Type), node.Syntax)));
            var facts = node.Symbol.Parameters.Select((p, i) => _logic.GetFacts(variables[i], scope.Substitute(ContractManager.GetInputType(p)), heap));
            context = context.Bind([heap, .. variables], Expr.And([Logic.IsGood(heap), .. facts])) with { IsLambda = true };
            scope = Logic.BindLambda(node, heap, variables, scope);
            CheckWellFormed(body, scope, context);
            CheckValue(body, _logic.Translate(body, scope), node.Symbol.ReturnTypeWithAnnotations, subset: null, scope, context);
        }

        /// <summary>A pure member only reads the objects of its frame.</summary>
        private void CheckRead(BoundExpression node, Expr reference, Context context)
        {
            if (_isPure && !_isPostcondition && !context.IsLambda && reference.Sort == Logic.Span)
                CheckFrameItem(reference, r => Logic.IsIn(r, GetOwnReads()), VerificationDiagnostic.ReadsViolation, node, context);
            else if (_isPure && !_isPostcondition && !context.IsLambda && reference.Sort == Logic.Ref)
                Check(Logic.IsIn(reference, GetOwnReads()), VerificationDiagnostic.ReadsViolation, node, context);
        }

        private ImmutableArray<Expr> GetOwnReads() => _ownReads ??= _logic.GetReads(_contract, s_oldHeap, CurrentScope.This, EntryArguments);

        private ImmutableArray<Expr>? _ownReads;

        /// <summary>The value satisfies the type of the location that receives it.</summary>
        private void CheckValue(BoundExpression node, Expr value, TypeWithAnnotations type, SubsetType? subset, Scope scope, Context context, VerificationDiagnostic nullDiagnostic = VerificationDiagnostic.NullForgivingUnproven, params object[] arguments)
        {
            CheckNullableView(node, scope.Substitute(type).Type, scope);
            CheckNotNull(node, value, type, scope, context, nullDiagnostic, arguments);

            // The arithmetic of the ghost code is not bounded, so that the type of an expression says nothing of its value.
            if (context.IsGhost && node.ConstantValueOpt is null)
                Check(_logic.GetNumberFacts(value, type.Type), VerificationDiagnostic.OverflowPossible, node, context, type.Type);

            if (subset is not null)
                Check(_logic.GetSubsetCondition(subset, value), VerificationDiagnostic.SubsetConstraintViolation, node, context, subset.Name);
        }

        /// <summary>
        /// A non-nullable type excludes null, and the facts of a tuple type exclude it from each component of such a type, so that the
        /// value that is received has to exclude it too. The facts of <c>T?</c> are the ones of <c>T</c> when there is a value, which
        /// the guard says.
        /// </summary>
        private void CheckNotNull(BoundExpression node, Expr value, TypeWithAnnotations type, Scope scope, Context context, VerificationDiagnostic nullDiagnostic, object[] arguments, Expr? guard = null)
        {
            if (Logic.IsNonNullable(type) && !IsKnownNotNull(node, scope) && _logic.GetExcluded(type.Type) is { } none && none.Sort == value.Sort)
            {
                var notNull = Expr.Not(Expr.Equal(value, none));
                Check(guard is null ? notNull : Expr.Implies(guard, notNull), nullDiagnostic, node, context, arguments);
            }

            // The facts of the location are the ones of its type in the scope, which is also where the value has its sort.
            var substituted = scope.Substitute(type);
            if (substituted.Type.IsTupleType)
            {
                var (sort, _, items) = _logic.GetTuple(substituted.Type);
                if (sort != value.Sort)
                    throw Logic.Unsupported(node, "a tuple value whose sort is not the one of its location");

                // The components of a tuple literal have their own nodes, which keep the question trivial when a component cannot be null.
                var elements = ((NamedTypeSymbol)substituted.Type).TupleElementTypesWithAnnotations;
                var literal = RemoveConversions(node) is BoundTupleExpression tuple && tuple.Arguments.Length == items.Length ? tuple : null;
                for (int i = 0; i < items.Length; i++)
                    CheckNotNull(literal?.Arguments[i] ?? node, Expr.Apply(items[i].Name, items[i].Sort, value), elements[i], scope, context, nullDiagnostic, arguments, guard);
            }
            else if (substituted.Type.IsNullableType() && substituted.Type.GetNullableUnderlyingType().IsTupleType)
            {
                var (sort, empty, _, content) = _logic.GetNullable(substituted.Type);
                if (sort != value.Sort)
                    throw Logic.Unsupported(node, "a tuple value whose sort is not the one of its location");

                var hasValue = Expr.Not(Expr.Equal(value, empty));
                CheckNotNull(node, Expr.Apply(content.Name, content.Sort, value), substituted.Type.GetNullableUnderlyingTypeWithAnnotations(), scope, context, nullDiagnostic, arguments, guard is null ? hasValue : Expr.And(guard, hasValue));
            }
        }

        /// <summary>
        /// A branch of a conditional, of a switch or of a coalescing, and a component of a tuple literal, has no conversion node of
        /// its own when it differs from the expression only in nullability, so that each one is checked against the type of the
        /// expression, wherever the expression goes.
        /// </summary>
        private void CheckBranchViews(BoundExpression node, Scope scope)
        {
            if (node.Type is not { } type)
                return;

            var target = scope.Substitute(type);
            switch (node)
            {
                case BoundConditionalOperator conditional:
                    CheckNullableView(conditional.Consequence, target, scope);
                    CheckNullableView(conditional.Alternative, target, scope);
                    break;

                case BoundSwitchExpression switchExpression:
                    foreach (var arm in switchExpression.SwitchArms)
                        CheckNullableView(arm.Value, target, scope);

                    break;

                case BoundNullCoalescingOperator { LeftOperand: { Type: { } leftType } left } coalescing:
                    // "a ?? b" gives the content of a when a is a nullable value.
                    var source = scope.Substitute(leftType);
                    CheckNullableView(left, source.IsNullableType() && !target.IsNullableType() ? source.GetNullableUnderlyingType() : source, target);
                    CheckNullableView(coalescing.RightOperand, target, scope);
                    break;

                case BoundTupleExpression tuple when target is NamedTypeSymbol { IsTupleType: true } named && named.TupleElementTypesWithAnnotations.Length == tuple.Arguments.Length:
                    for (int i = 0; i < tuple.Arguments.Length; i++)
                        CheckNullableView(tuple.Arguments[i], named.TupleElementTypesWithAnnotations[i].Type, scope);

                    break;
            }
        }

        private void CheckNullableView(BoundExpression node, TypeSymbol target, Scope scope)
        {
            if (node.Type is { } type)
                CheckNullableView(node, scope.Substitute(type), target);
        }

        /// <summary>
        /// A view of a generic type whose type arguments differ in nullability lets a write break the facts of the object: the members
        /// of <c>Box&lt;T&gt;</c> are verified once and suppose that a field of type <c>T</c> is not <c>null[T]</c>, while through a
        /// <c>Box&lt;string?&gt;</c> view of a <c>Box&lt;string&gt;</c>, <c>b.Value = null</c> has nothing to prove. C# only warns
        /// (CS8619, CS8620). The view is refused when C# converts the type if the nullability is ignored and not otherwise, so that the
        /// covariance of an <c>out</c> type parameter, which cannot write, stays accepted.
        /// </summary>
        private void CheckNullableView(BoundNode node, TypeSymbol source, TypeSymbol target)
        {
            if (source.Equals(target, TypeCompareKind.ConsiderEverything))
                return;

            // The components of a tuple are copied: only the views that they contain matter.
            if (source is NamedTypeSymbol { IsTupleType: true } sourceTuple && target is NamedTypeSymbol { IsTupleType: true } targetTuple
                && sourceTuple.TupleElementTypesWithAnnotations.Length == targetTuple.TupleElementTypesWithAnnotations.Length)
            {
                foreach (var (from, to) in sourceTuple.TupleElementTypesWithAnnotations.Zip(targetTuple.TupleElementTypesWithAnnotations, (s, t) => (s.Type, t.Type)))
                    CheckNullableView(node, from, to);

                return;
            }

            var conversions = _contracts.Conversions;
            var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            if (conversions.WithNullability(false).ClassifyImplicitConversionFromType(source, target, ref useSiteInfo).Exists
                && !conversions.WithNullability(true).ClassifyImplicitConversionFromType(source, target, ref useSiteInfo).Exists)
            {
                throw Logic.Unsupported(node, $"the view '{target}' of a value of type '{source}', whose type arguments differ in nullability,");
            }
        }

        private static BoundExpression RemoveConversions(BoundExpression node)
        {
            while (node is BoundConversion conversion)
                node = conversion.Operand;

            return node;
        }

        /// <summary>The question would be trivial.</summary>
        private static bool IsKnownNotNull(BoundExpression node, Scope scope) => RemoveConversions(node) switch
        {
            BoundThisReference or BoundArrayCreation or BoundLambda or BoundCollectionExpression => true,

            // "new U(a)" is the empty union when a is null.
            BoundObjectCreationExpression creation => !Logic.IsUnion(creation.Type),
            BoundLiteral { ConstantValueOpt.IsNull: false } => true,
            BoundLocal local => scope.Values?.ContainsKey(local) != true && Logic.IsNonNullable(local.LocalSymbol.TypeWithAnnotations) && local.LocalSymbol is not ContractLocalSymbol,
            BoundParameter parameter => Logic.IsNonNullable(ContractManager.GetVariableType(parameter.ParameterSymbol)) && parameter.ParameterSymbol.RefKind == RefKind.None,
            _ => false,
        };
    }
}
