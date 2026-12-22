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
    // The value of the expressions that have no effect. What must be proven before the value is used is the responsibility of
    // MemberVerifier.CheckWellFormed, so that a proven assertion never relies on an ill-formed expression.
    internal sealed partial class Logic
    {
        /// <summary>The variables of the patterns, whose value is a part of the matched value.</summary>
        private readonly Dictionary<Symbol, Expr> _patternVariables = new(ReferenceEqualityComparer.Instance);

        /// <summary>The quantifiers without trigger.</summary>
        internal List<SyntaxNode> QuantifiersWithoutTrigger { get; } = [];

        internal Expr Translate(BoundExpression node, Scope scope)
        {
            if (scope.Values is not null && scope.Values.TryGetValue(node, out var value))
                return value;

            ThrowIfErroneous(node);
            ThrowIfUnionMember(node);
            if (node.ConstantValueOpt is { IsBad: false } constant)
                return TranslateConstant(node, constant, scope);

            switch (node)
            {
                case BoundLocal local:
                    return scope.Variables.TryGetValue(local.LocalSymbol, out value) || _patternVariables.TryGetValue(local.LocalSymbol, out value)
                        ? value
                        : local.LocalSymbol is ContractLocalSymbol { Kind: ContractLocalKind.Result } ? GetResult(scope.Substitute(local.Type))
                        : GetLocal(local.LocalSymbol, scope);

                case BoundParameter parameter:
                    return scope.Variables.TryGetValue(parameter.ParameterSymbol, out value) ? value : throw Unsupported(node, $"the variable '{parameter.ParameterSymbol.Name}' of another member");

                case BoundThisReference or BoundBaseReference when scope.This is { } instance:
                    return instance;

                case BoundFieldAccess field:
                    return TranslateField(field, scope);

                case BoundPropertyAccess property:
                    return TranslateProperty(property, property.PropertySymbol, property.ReceiverOpt, scope);

                case BoundIndexerAccess indexer:
                    return TranslateIndexer(indexer, scope);

                case BoundArrayAccess { Indices: [var index] } array:
                    return ReadElement(scope.Heap, Translate(array.Expression, scope), Translate(index, scope), (ArrayTypeSymbol)scope.Substitute(array.Expression.Type!), node.Syntax);

                case BoundArrayLength length:
                    return ArrayLength(Translate(length.Expression, scope));

                case BoundImplicitIndexerAccess { Receiver: { Type: { } spanType } spanNode } access when IsSpan(spanType):
                    if (GetPart(access, scope) is { } part)
                        return part.Value;

                    var span = Translate(spanNode, scope);
                    return SequenceItem(SpanElements(scope.Heap, span, scope.Substitute(spanType), node.Syntax), GetIndex(access.Argument, span, scope));

                case BoundCall call:
                    return TranslateCall(call, scope);

                case BoundUnaryOperator unary:
                    return TranslateUnary(unary, scope);

                case BoundBinaryOperator binary:
                    return TranslateBinary(binary, scope);

                case BoundConditionalOperator conditional:
                    return Expr.If(Translate(conditional.Condition, scope), Translate(conditional.Consequence, scope), Translate(conditional.Alternative, scope));

                case BoundConversion conversion:
                    return TranslateConversion(conversion, scope);

                case BoundIsPatternExpression pattern:
                    // 'IsNegated' is for the decision dag: the pattern still has its 'not'.
                    return Match(Translate(pattern.Expression, scope), scope.Substitute(pattern.Expression.Type!), pattern.Pattern, scope);

                case BoundIsOperator isOperator:
                    return IsOfType(Translate(isOperator.Operand, scope), scope.Substitute(isOperator.Operand.Type!), scope.Substitute(isOperator.TargetType.Type), node.Syntax);

                case BoundAsOperator asOperator:
                    var operand = Translate(asOperator.Operand, scope);
                    var target = scope.Substitute(asOperator.TargetType.Type);
                    return Expr.If(IsOfType(operand, scope.Substitute(asOperator.Operand.Type!), target, node.Syntax), operand, GetNull(target) ?? throw Unsupported(node, "this 'as' conversion"));

                case BoundSwitchExpression switchExpression:
                    return TranslateSwitch(switchExpression, scope);

                case BoundTupleExpression tuple when tuple.Type is not null:
                    var (sort, constructor, _) = GetTuple(scope.Substitute(tuple.Type));
                    return Expr.Apply(constructor, sort, tuple.Arguments.SelectAsArray(a => TranslateComponent(a, scope)));

                case BoundTupleBinaryOperator comparison:
                    return CompareTuples(comparison, comparison.Operators, GetTupleComponents(comparison.Left, scope), GetTupleComponents(comparison.Right, scope), scope);

                case BoundCollectionExpression collection:
                    return TranslateCollection(collection, scope);

                case BoundNullCoalescingOperator coalescing:
                    return TranslateNullCoalescing(coalescing, scope);

                case BoundConditionalAccess access:
                    return TranslateConditionalAccess(access, scope);

                case BoundConditionalReceiver when scope.ConditionalReceiver is { } receiver:
                    return receiver;

                case BoundWithExpression with:
                    return TranslateWith(with, scope);

                case BoundDefaultExpression or BoundDefaultLiteral when node.Type is not null:
                    return GetCreatedDefaultValue(node, scope.Substitute(node.Type));

                case BoundObjectCreationExpression creation:
                    return TranslateCreation(creation, scope);

                case BoundLambda lambda:
                    return TranslateLambda(lambda, scope);

                case BoundInterpolatedString interpolation:
                    throw UnsupportedInterpolation(interpolation);

                case BoundContractExpression contract:
                    return TranslateContent(contract, contract.Content, scope);

                default:
                    throw Unsupported(node, $"the construct '{node.Kind}'");
            }
        }

        internal static UnsupportedConstructException Unsupported(BoundNode node, string description) => new(node.Syntax, description);

        /// <summary>The value of a contract or of a pure member is a function of the state, and the text also depends on the current culture.</summary>
        internal static UnsupportedConstructException UnsupportedInterpolation(BoundInterpolatedString node)
            => Unsupported(node, "an interpolated string in a contract or a pure member");

        /// <summary>
        /// An expression that the binder has rejected has no meaning: its arguments may not even match the parameters. It may come
        /// from the contract of another member, or its error may be hidden by the one of the parser.
        /// </summary>
        internal static void ThrowIfErroneous(BoundExpression node)
        {
            if (node.HasErrors)
                throw Unsupported(node, "an expression that contains errors");
        }

        /// <summary>The variable of the intermediate language that contains the value of a local variable.</summary>
        internal Variable GetLocal(LocalSymbol local, Scope scope)
            => new(GetName(local.Name is null or "" ? "temp" : local.Name, local), GetSort(scope.Substitute(local.Type)));

        /// <summary>The result of the verified member. In an iterator, it is the sequence of the elements that it has yielded.</summary>
        internal Variable GetResult(TypeSymbol type) => new(".result", GetSort(type));

        internal Variable GetParameter(ParameterSymbol parameter) => new(GetName(parameter.Name, parameter), GetSort(parameter.Type));

        private Expr TranslateConstant(BoundExpression node, ConstantValue constant, Scope scope)
            // A nullable value is compared to a literal without type.
            => constant.IsNull && node.Type is null ? Null
                : constant.IsNull ? GetDefaultValue(scope.Substitute(node.Type!), node.Syntax)
                : constant.IsString ? GetString(constant.StringValue!)
                : constant.IsBoolean ? Expr.Bool(constant.BooleanValue)
                : constant.IsChar ? Expr.Int(constant.CharValue)
                : constant.IsDecimal ? GetDecimal(constant.DecimalValue)
                : constant.IsIntegral ? Expr.Int(constant.IsUnsigned ? constant.UInt64Value : constant.Int64Value)
                : constant.IsDefaultValue ? GetDefaultValue(scope.Substitute(node.Type!), node.Syntax)
                : constant.Discriminator is ConstantValueTypeDiscriminator.Double or ConstantValueTypeDiscriminator.Single ? GetFloating(constant.DoubleValue, scope.Substitute(node.Type!))
                : throw Unsupported(node, "this constant");

        #region Members

        /// <summary>The object that contains the static fields of a type.</summary>
        internal Expr GetStaticObject(NamedTypeSymbol type)
        {
            var name = $"static[{GetTypeName(type)}]";
            return Expr.Apply(name, Declare(name, [], Ref));
        }

        private Expr TranslateField(BoundFieldAccess node, Scope scope)
        {
            var field = node.FieldSymbol;
            var type = scope.Substitute(node.Type);
            if (field.IsStatic)
                return ReadField(scope.Heap, GetStaticObject(field.ContainingType), field, type, node.Syntax);

            var receiver = Translate(node.ReceiverOpt!, scope);
            if (field.ContainingType.IsTupleType)
                return Expr.Apply(GetTuple(scope.Substitute(field.ContainingType)).Items[field.TupleElementIndex].Name, GetSort(type, node.Syntax), receiver);

            return ReadField(scope.Heap, receiver, field, type, node.Syntax);
        }

        private Expr TranslateProperty(BoundExpression node, PropertySymbol property, BoundExpression? receiver, Scope scope)
        {
            var container = property.ContainingType;
            if (property.IsStatic)
            {
                if (container.Equals(_contracts.IntegerType) && _contracts.IsIntrinsic(property))
                    return Expr.Int(property.Name switch { "Zero" => 0, "One" => 1, _ => -1 });

                if (IsSpan(container))
                    return GetDefaultValue(scope.Substitute(container), node.Syntax);

                return _contracts.GetStoredField(property) is { } staticField
                    ? ReadField(scope.Heap, GetStaticObject(container), staticField, scope.Substitute(property.Type), node.Syntax)
                    : Call(node.Syntax, scope.Substitute(property.GetMethod!), instance: null, [], scope);
            }

            var instance = Translate(receiver!, scope);
            if (GetIntrinsicProperty(instance, property, scope.Substitute(receiver!.Type!)) is { } value)
                return value;

            return _contracts.GetStoredField(property) is { } field
                ? ReadField(scope.Heap, instance, field, scope.Substitute(property.Type), node.Syntax)
                : Call(node.Syntax, scope.Substitute(property.GetOwnOrInheritedGetMethod()!), instance, [], scope);
        }

        /// <summary>The value of a property that the verifier interprets, or null.</summary>
        internal Expr? GetIntrinsicProperty(Expr instance, PropertySymbol property, TypeSymbol type)
        {
            if (type.IsNullableType())
            {
                var (_, none, _, content) = GetNullable(type);
                return property.Name == "HasValue" ? Expr.Not(Expr.Equal(instance, none)) : Expr.Apply(content.Name, content.Sort, instance);
            }

            if (property.Name == "Length" && type.SpecialType == SpecialType.System_String)
                return StringLength(instance);

            if (property.Name == "Length" && type is ArrayTypeSymbol)
                return ArrayLength(instance);

            if (instance.Sort == Span)
                return property.Name == "IsEmpty" ? Expr.Equal(SpanLength(instance), Expr.Int(0)) : SpanLength(instance);

            if (_contracts.GetDatatype(type) is not null)
                return property.OriginalDefinition is SynthesizedRecordPropertySymbol ? GetComponent(instance, property) : null;

            return (ContractManager.GetGhostCollection(type), property.Name) switch
            {
                (GhostCollectionKind.Sequence, "Length") => SequenceLength(instance),
                (GhostCollectionKind.Set, "Count") => Expr.Apply($"set.count<{instance.Sort.Arguments[0]}>", Sort.Int, instance),
                (GhostCollectionKind.Multiset, "Count") => Expr.Apply($"multiset.count<{instance.Sort.Arguments[0]}>", Sort.Int, instance),
                (GhostCollectionKind.Map, "Count") => Expr.Apply($"set.count<{instance.Sort.Arguments[0]}>", Sort.Int, MapKeys(instance)),
                (GhostCollectionKind.Map, "Keys") => MapKeys(instance),
                _ => null,
            };
        }

        internal static Expr StringLength(Expr value) => Expr.Apply("string.length", Sort.Int, value);

        internal static Expr MapKeys(Expr map) => Expr.Apply($"map.keys<{map.Sort.Arguments[0]},{map.Sort.Arguments[1]}>", new Sort("Set", map.Sort.Arguments[0]), map);

        private Expr TranslateIndexer(BoundIndexerAccess node, Scope scope)
        {
            var instance = Translate(node.ReceiverOpt!, scope);
            var arguments = GetArguments(node.Arguments, node.ArgsToParamsOpt, node.Expanded, node.Indexer.Parameters, node).SelectAsArray(a => Translate(a, scope));
            var type = scope.Substitute(node.ReceiverOpt!.Type!);
            if (type.SpecialType == SpecialType.System_String)
                return Expr.Apply("string.at", Sort.Int, instance, arguments[0]);

            if (instance.Sort == Span)
                return SequenceItem(SpanElements(scope.Heap, instance, type, node.Syntax), arguments[0]);

            switch (ContractManager.GetGhostCollection(type))
            {
                case GhostCollectionKind.Sequence:
                    return SequenceItem(instance, arguments[0]);
                case GhostCollectionKind.Multiset:
                    return Expr.Apply($"multiset.at<{arguments[0].Sort}>", Sort.Int, instance, arguments[0]);
                case GhostCollectionKind.Map:
                    return Expr.Apply($"map.at<{instance.Sort.Arguments[0]},{instance.Sort.Arguments[1]}>", instance.Sort.Arguments[1], instance, arguments[0]);
                default:
                    return Call(node.Syntax, scope.Substitute(node.Indexer.GetOwnOrInheritedGetMethod()!), instance, arguments, scope);
            }
        }

        /// <summary>The arguments in the order of the parameters.</summary>
        internal static ImmutableArray<BoundExpression> GetArguments(
            ImmutableArray<BoundExpression> arguments, ImmutableArray<int> argsToParams, bool expanded, ImmutableArray<ParameterSymbol> parameters, BoundExpression node)
        {
            if (expanded)
                throw Unsupported(node, "a call with a variable number of arguments");

            if (arguments.Length != parameters.Length)
                throw Unsupported(node, "this call");

            return argsToParams.IsDefault ? arguments : parameters.SelectAsArray((p, i) => arguments[argsToParams.IndexOf(i)]);
        }

        internal static ImmutableArray<BoundExpression> GetArguments(BoundCall node)
            => GetArguments(node.Arguments, node.ArgsToParamsOpt, node.Expanded, node.Method.Parameters, node);

        private Expr TranslateCall(BoundCall node, Scope scope)
        {
            if (GetPart(node, scope) is { } part)
                return part.Value;

            var method = node.Method;
            var arguments = GetArguments(node).SelectAsArray(a => Translate(a, scope));
            if (method.MethodKind == MethodKind.DelegateInvoke)
                return Invoke(scope.Heap, Translate(node.ReceiverOpt!, scope), arguments, GetSort(scope.Substitute(method.ReturnType), node.Syntax));

            if (IsFloating(method.ContainingType) && _contracts.IsIntrinsic(method))
            {
                var kind = GetKind(arguments[0]);
                return method.Name switch
                {
                    "IsNaN" => Expr.Equal(kind, Expr.Int(2)),
                    "IsFinite" => IsFinite(arguments[0]),
                    "IsInfinity" => Expr.Or(Expr.Equal(kind, Expr.Int(1)), Expr.Equal(kind, Expr.Int(-1))),
                    "IsPositiveInfinity" => Expr.Equal(kind, Expr.Int(1)),
                    _ => Expr.Equal(kind, Expr.Int(-1)),
                };
            }

            if (ContractManager.IsPreludeType(method.ContainingType, "ContractFunctions"))
            {
                var argument = arguments[0];
                switch (method.Name)
                {
                    case "multiset":
                        return Expr.Apply($"multiset.of<{argument.Sort.Arguments[0]}>", new Sort("Multiset", argument.Sort.Arguments), argument);

                    case "fresh":
                        return ForEachObject(argument, r => Expr.Not(IsAllocated(scope.OldHeap, r)));

                    case "unchanged":
                        return ForEachObject(argument, r =>
                        {
                            var field = CreateBoundVariable("f", Field);
                            var current = ReadBox(scope.Heap, r, field);
                            var old = ReadBox(scope.OldHeap, r, field);
                            return Expr.ForAll([field], Expr.Equal(current, old), [current], [old]);
                        });
                }
            }

            var instance = node.ReceiverOpt is null or BoundTypeExpression || method.IsStatic ? null : Translate(node.ReceiverOpt, scope);
            if (instance is not null && method.Name == "GetValueOrDefault" && method.ContainingType.IsNullableType())
            {
                var type = scope.Substitute(method.ContainingType);
                return Expr.If(
                    Expr.Equal(instance, GetNullable(type).None),
                    arguments.IsEmpty ? GetDefaultValue(type.GetNullableUnderlyingType(), node.Syntax) : arguments[0],
                    GetNullableValue(instance, type));
            }

            return Call(node.Syntax, scope.Substitute(method), instance, arguments, scope);

            Expr ForEachObject(Expr argument, Func<Expr, Expr> condition)
            {
                if (argument.Sort == Ref)
                    return condition(argument);

                var item = CreateBoundVariable("x", Ref);
                var body = Expr.Implies(Contains(argument, item), condition(item));
                return Expr.ForAll([item], body, TriggerFinder.Find([item], body));
            }
        }

        /// <summary>Applies a <c>pure Func</c>. Its value can depend on the heap, because a lambda can read it.</summary>
        internal Expr Invoke(Expr heap, Expr function, ImmutableArray<Expr> arguments, Sort result)
        {
            var name = $"invoke[{string.Join(";", arguments.Select(a => Mangle(a.Sort)))}:{Mangle(result)}]";
            return Expr.Apply(name, Declare(name, [Heap, Ref, .. arguments.Select(a => a.Sort)], result), [heap, function, .. arguments]);
        }

        private Expr TranslateComponent(BoundExpression node, Scope scope)
        {
            var value = Translate(node, scope);
            return scope.Track is null ? value : scope.Track(node, value);
        }

        private Expr TranslateCreation(BoundObjectCreationExpression node, Scope scope)
        {
            if (GetPart(node, scope) is { } part)
                return part.Value;

            var type = scope.Substitute(node.Type);
            var nodes = GetArguments(node.Arguments, node.ArgsToParamsOpt, node.Expanded, node.Constructor.Parameters, node);
            var arguments = nodes.SelectAsArray(a => Translate(a, scope));
            if (IsUnion(type))
                return CreateUnion(node, arguments, scope);

            if (type.IsNullableType() && arguments.Length <= 1)
                return arguments.IsEmpty ? GetNullable(type).None : Expr.Apply(GetNullable(type).Some, GetSort(type), arguments);

            if (_contracts.IsDatatype(type) && node.InitializerExpressionOpt is null && _contracts.IsPositionalConstructor(node.Constructor))
                return Construct((NamedTypeSymbol)type, scope.Track is null ? arguments : nodes.SelectAsArray((a, i, values) => scope.Track(a, values[i]), arguments));

            throw Unsupported(node, "this object creation");
        }

        #endregion

        #region Operators

        /// <summary>The expression is inside of <c>unchecked(…)</c> or of an <c>unchecked</c> block.</summary>
        internal static bool IsUnchecked(SyntaxNode syntax)
        {
            for (SyntaxNode? current = syntax; current is not (null or MemberDeclarationSyntax); current = current.Parent)
            {
                if (current is CheckedExpressionSyntax or CheckedStatementSyntax)
                    return current.Kind() is SyntaxKind.UncheckedExpression or SyntaxKind.UncheckedStatement;
            }

            return false;
        }

        /// <summary>The result of an operation in an <c>unchecked</c> context.</summary>
        internal static Expr Wrap(Expr value, TypeSymbol type)
            => GetRange(type) is { } range ? Expr.Apply("int.wrap", Sort.Int, value, Expr.Int(range.Low), Expr.Int(range.High - range.Low + 1)) : value;

        private Expr TranslateUnary(BoundUnaryOperator node, Scope scope)
        {
            if (node.OperatorKind.IsUserDefined() && !(node.MethodOpt is { } method && _contracts.IsIntrinsic(method)))
                return node.OperatorKind.IsLifted() ? throw Unsupported(node, "a user-defined operator on nullable values") :  Call(node.Syntax, scope.Substitute(node.MethodOpt!), instance: null, [Translate(node.Operand, scope)], scope);

            var operand = Translate(node.Operand, scope);
            var type = scope.Substitute(node.Operand.Type!);
            return node.OperatorKind.IsLifted()
                ? Lift(operand, type, value => ApplyUnary(node, value, type.GetNullableUnderlyingType()))
                : ApplyUnary(node, operand, type);
        }

        private static Expr ApplyUnary(BoundUnaryOperator node, Expr operand, TypeSymbol type)
        {
            return node.OperatorKind.Operator() switch
            {
                UnaryOperatorKind.LogicalNegation => Expr.Not(operand),
                UnaryOperatorKind.UnaryPlus when operand.Sort == Sort.Int || operand.Sort == Sort.Real || operand.Sort == Floating => operand,
                UnaryOperatorKind.UnaryMinus when operand.Sort == Sort.Int => ApplyArithmetic(Expr.Int(0) - operand, type, node.Syntax),
                UnaryOperatorKind.UnaryMinus when operand.Sort == Sort.Real => Expr.Apply("decimal.negate<Real>", Sort.Real, operand),
                UnaryOperatorKind.UnaryMinus when operand.Sort == Floating => Expr.Apply("float.negate<Floating>", Floating, operand),
                _ => throw Unsupported(node, "this operator"),
            };
        }

        private static Expr ApplyArithmetic(Expr result, TypeSymbol type, SyntaxNode syntax) => IsUnchecked(syntax) ? Wrap(result, type) : result;

        private Expr TranslateBinary(BoundBinaryOperator node, Scope scope)
        {
            // The left operands can be nested very deep.
            var left = Translate(node.Left, scope);
            var right = Translate(node.Right, scope);
            var kind = node.OperatorKind;
            if (kind.IsUserDefined() && node.BinaryOperatorMethod is { } method && !_contracts.IsIntrinsic(method) && !_contracts.IsDatatypeMember(method))
                return Call(node.Syntax, scope.Substitute(method), instance: null, [left, right], scope);

            return ApplyBinary(node, kind, left, right, scope.Substitute(node.Left.Type ?? node.Right.Type ?? node.Type), scope.Substitute(node.Type), scope.IsCompiled);
        }

        /// <param name="operandType">The type of the left operand.</param>
        /// <param name="isCompiled">See <see cref="Scope.IsCompiled"/>.</param>
        internal Expr ApplyBinary(BoundNode node, BinaryOperatorKind kind, Expr left, Expr right, TypeSymbol operandType, TypeSymbol resultType, bool isCompiled)
        {
            if (kind.OperandTypes() == BinaryOperatorKind.NullableNull)
            {
                var (sort, none, _, _) = GetNullable(operandType);
                left = left.Sort == sort ? left : none;
                right = right.Sort == sort ? right : none;
            }
            else if (kind.IsLifted() && kind.Operator() is not (BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual))
            {
                if (!operandType.IsNullableType() || left.Sort != right.Sort)
                    throw Unsupported(node, "this operator on nullable values");

                var none = GetNullable(operandType).None;
                var underlying = operandType.GetNullableUnderlyingType();
                if (!kind.IsComparison())
                {
                    if (!resultType.IsNullableType() || GetSort(resultType) != left.Sort)
                        throw Unsupported(node, "this operator on nullable values");

                    // "false & null" is false and "true | null" is true: the other operand does not matter.
                    if (underlying.SpecialType == SpecialType.System_Boolean && kind.Operator() is BinaryOperatorKind.And or BinaryOperatorKind.Or)
                    {
                        var decisive = Expr.Apply(GetNullable(operandType).Some, left.Sort, Expr.Bool(kind.Operator() == BinaryOperatorKind.Or));
                        return Expr.If(
                            Expr.Or(Expr.Equal(left, decisive), Expr.Equal(right, decisive)), decisive,
                            Expr.If(Expr.Equal(left, none), none, right));
                    }

                    return Lift(
                        left, operandType,
                        l => ApplyBinary(node, kind & ~BinaryOperatorKind.Lifted, l, GetNullableValue(right, operandType), underlying, resultType.GetNullableUnderlyingType(), isCompiled), right);
                }

                // A comparison with null is false.
                return Expr.And(
                    Expr.Not(Expr.Equal(left, none)), Expr.Not(Expr.Equal(right, none)),
                    ApplyBinary(node, kind & ~BinaryOperatorKind.Lifted, GetNullableValue(left, operandType), GetNullableValue(right, operandType), underlying, resultType, isCompiled));
            }

            var collection = ContractManager.GetGhostCollection(operandType);
            switch (kind.Operator())
            {
                case BinaryOperatorKind.Equal:
                    return AreEqual(left, right, node);
                case BinaryOperatorKind.NotEqual:
                    return Expr.Not(AreEqual(left, right, node));
                case BinaryOperatorKind.And when left.Sort == Sort.Bool:
                    return Expr.And(left, right);
                case BinaryOperatorKind.Or when left.Sort == Sort.Bool:
                    return Expr.Or(left, right);
                case BinaryOperatorKind.Xor when left.Sort == Sort.Bool:
                    return Expr.Not(Expr.Equal(left, right));
            }

            if (collection != GhostCollectionKind.None)
            {
                var element = left.Sort.Arguments[0];
                return (collection, kind.Operator()) switch
                {
                    (GhostCollectionKind.Sequence, BinaryOperatorKind.Addition) => Expr.Apply($"seq.concat<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Set, BinaryOperatorKind.Addition) => Expr.Apply($"set.union<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Set, BinaryOperatorKind.Multiplication) => Expr.Apply($"set.intersection<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Set, BinaryOperatorKind.Subtraction) => Expr.Apply($"set.difference<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Set, BinaryOperatorKind.LessThanOrEqual) => Expr.Apply($"set.subset<{element}>", Sort.Bool, left, right),
                    (GhostCollectionKind.Set, BinaryOperatorKind.GreaterThanOrEqual) => Expr.Apply($"set.subset<{element}>", Sort.Bool, right, left),
                    (GhostCollectionKind.Multiset, BinaryOperatorKind.Addition) => Expr.Apply($"multiset.union<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Multiset, BinaryOperatorKind.Multiplication) => Expr.Apply($"multiset.intersection<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Multiset, BinaryOperatorKind.Subtraction) => Expr.Apply($"multiset.difference<{element}>", left.Sort, left, right),
                    (GhostCollectionKind.Multiset, BinaryOperatorKind.LessThanOrEqual) => Expr.Apply($"multiset.subset<{element}>", Sort.Bool, left, right),
                    (GhostCollectionKind.Multiset, BinaryOperatorKind.GreaterThanOrEqual) => Expr.Apply($"multiset.subset<{element}>", Sort.Bool, right, left),
                    _ => throw Unsupported(node, "this operator"),
                };
            }

            if (left.Sort == Sort.Real && right.Sort == Sort.Real)
            {
                if (GetDecimalResult(kind, left, right) is { } exact)
                    return isCompiled ? Round(exact) : exact;

                return kind.Operator() switch
                {
                    BinaryOperatorKind.LessThan => left < right,
                    BinaryOperatorKind.LessThanOrEqual => left <= right,
                    BinaryOperatorKind.GreaterThan => left > right,
                    BinaryOperatorKind.GreaterThanOrEqual => left >= right,
                    _ => throw Unsupported(node, "this operator"),
                };
            }

            if (left.Sort == Floating && right.Sort == Floating)
            {
                return GetFloatingResult(kind, left, right, resultType) ?? kind.Operator() switch
                {
                    BinaryOperatorKind.LessThan => IsLess(left, right),
                    BinaryOperatorKind.LessThanOrEqual => Expr.Or(IsLess(left, right), AreEqualNumbers(left, right)),
                    BinaryOperatorKind.GreaterThan => IsLess(right, left),
                    BinaryOperatorKind.GreaterThanOrEqual => Expr.Or(IsLess(right, left), AreEqualNumbers(left, right)),
                    _ => throw Unsupported(node, "this operator"),
                };
            }

            if (left.Sort != Sort.Int || right.Sort != Sort.Int)
                throw Unsupported(node, "this operator");

            return kind.Operator() switch
            {
                BinaryOperatorKind.LessThan => left < right,
                BinaryOperatorKind.LessThanOrEqual => left <= right,
                BinaryOperatorKind.GreaterThan => left > right,
                BinaryOperatorKind.GreaterThanOrEqual => left >= right,
                BinaryOperatorKind.Addition => ApplyArithmetic(left + right, resultType, node.Syntax),
                BinaryOperatorKind.Subtraction => ApplyArithmetic(left - right, resultType, node.Syntax),
                BinaryOperatorKind.Multiplication => ApplyArithmetic(left * right, resultType, node.Syntax),
                BinaryOperatorKind.Division => Expr.Apply("int.div", Sort.Int, left, right),
                BinaryOperatorKind.Remainder => Expr.Apply("int.rem", Sort.Int, left, right),
                _ => throw Unsupported(node, "this operator"),
            };
        }

        /// <summary>The mathematical result of an arithmetic operator of <c>decimal</c>, or null for another operator.</summary>
        internal static Expr? GetDecimalResult(BinaryOperatorKind kind, Expr left, Expr right) => kind.Operator() switch
        {
            BinaryOperatorKind.Addition => left + right,
            BinaryOperatorKind.Subtraction => left - right,
            BinaryOperatorKind.Multiplication => left * right,
            BinaryOperatorKind.Division => left / right,
            BinaryOperatorKind.Remainder => Expr.Apply("decimal.rem<Real>", Sort.Real, left, right),
            _ => null,
        };

        /// <summary>The equality of the source. The one of two collections compares their elements.</summary>
        internal static Expr AreEqual(Expr left, Expr right, BoundNode? node = null)
        {
            if (left.Sort != right.Sort)
                throw new UnsupportedConstructException(node?.Syntax, "this comparison");

            var arguments = string.Join(",", left.Sort.Arguments);
            return left.Sort.Name switch
            {
                "Floating" => AreEqualNumbers(left, right),
                "Nullable[Floating]" => Expr.Or(
                    Expr.And(Expr.Equal(left, Expr.Apply("Nullable[Floating].null", left.Sort)), Expr.Equal(right, Expr.Apply("Nullable[Floating].null", left.Sort))),
                    Expr.And(
                        Expr.Not(Expr.Equal(left, Expr.Apply("Nullable[Floating].null", left.Sort))), Expr.Not(Expr.Equal(right, Expr.Apply("Nullable[Floating].null", left.Sort))),
                        AreEqualNumbers(Expr.Apply("Nullable[Floating].Value", Floating, left), Expr.Apply("Nullable[Floating].Value", Floating, right)))),
                "Seq" => Expr.Apply($"seq.equal<{arguments}>", Sort.Bool, left, right),
                "Set" => Expr.Apply($"set.equal<{arguments}>", Sort.Bool, left, right),
                "Multiset" => Expr.Apply($"multiset.equal<{arguments}>", Sort.Bool, left, right),
                "Map" => Expr.Apply($"map.equal<{arguments}>", Sort.Bool, left, right),
                _ => Expr.Equal(left, right),
            };
        }

        /// <summary>The operator of each component decides, like in the compiled code: it can be the one of a class.</summary>
        private Expr CompareTuples(
            BoundTupleBinaryOperator node, TupleBinaryOperatorInfo.Multiple operators, ImmutableArray<(Expr Value, TypeSymbol? Type)> left, ImmutableArray<(Expr Value, TypeSymbol? Type)> right, Scope scope)
        {
            bool isEqual = node.OperatorKind.Operator() == BinaryOperatorKind.Equal;
            if (operators.Operators.Length != left.Length || left.Length != right.Length)
                throw Unsupported(node, "this comparison");

            var results = operators.Operators.Select((o, i) => compare(o, left[i], right[i]));
            return isEqual ? Expr.And(results) : Expr.Or(results);

            Expr compare(TupleBinaryOperatorInfo info, (Expr Value, TypeSymbol? Type) left, (Expr Value, TypeSymbol? Type) right)
            {
                switch (info)
                {
                    case TupleBinaryOperatorInfo.NullNull:
                        return Expr.Bool(isEqual);

                    case TupleBinaryOperatorInfo.Multiple multiple when left.Type is { IsTupleType: true } && right.Type is { IsTupleType: true }:
                        return CompareTuples(node, multiple, getComponents(left.Value, left.Type), getComponents(right.Value, right.Type), scope);

                    case TupleBinaryOperatorInfo.Single { Kind: var kind } single when (left.Type ?? right.Type) is { } type:
                        if (kind.IsUserDefined() && !(_contracts.IsIntrinsic(single.MethodSymbolOpt!) || _contracts.IsDatatypeMember(single.MethodSymbolOpt!) && (!scope.IsCompiled || _contracts.HasStructuralEquality(type))))
                            throw Unsupported(node, "the operator of a component, which is not the one of the language");

                        return ApplyBinary(node, kind, left.Value, right.Value, type, node.Type, scope.IsCompiled);

                    default:
                        throw Unsupported(node, "this comparison");
                }
            }

            ImmutableArray<(Expr, TypeSymbol?)> getComponents(Expr value, TypeSymbol type)
                => GetTupleComponents(value, type).SelectAsArray(c => (c.Value, (TypeSymbol?)c.Type));
        }

        /// <summary>The components of an operand. A literal can have one without type, like <c>null</c>.</summary>
        private ImmutableArray<(Expr Value, TypeSymbol? Type)> GetTupleComponents(BoundExpression node, Scope scope)
            => node is BoundTupleExpression tuple ? tuple.Arguments.SelectAsArray(a => (Translate(a, scope), a.Type is { } type ? scope.Substitute(type) : null))
                : node.Type is { } type && scope.Substitute(type) is { IsTupleType: true } target ? GetTupleComponents(Translate(node, scope), target).SelectAsArray(c => (c.Value, (TypeSymbol?)c.Type))
                : throw Unsupported(node, "this comparison");

        private Expr TranslateNullCoalescing(BoundNullCoalescingOperator node, Scope scope)
        {
            var left = Translate(node.LeftOperand, scope);
            var type = scope.Substitute(node.LeftOperand.Type!);
            var isNull = Expr.Equal(left, GetNull(type) ?? throw Unsupported(node, "this '??' operator"));
            var right = Translate(node.RightOperand, scope);
            var value = ConvertCoalesced(node, left, scope);
            return value.Sort == right.Sort ? Expr.If(isNull, right, value) : throw Unsupported(node, "this '??' operator");
        }

        /// <summary>The value of the operator <c>??</c> when its left operand is not null.</summary>
        internal Expr ConvertCoalesced(BoundNullCoalescingOperator node, Expr left, Scope scope)
        {
            var type = scope.Substitute(node.LeftOperand.Type!);
            if (type.IsNullableType() && GetSort(scope.Substitute(node.Type), node.Syntax) != left.Sort)
            {
                left = GetNullableValue(left, type);
                type = type.GetNullableUnderlyingType();
            }

            return ApplyConversion(node.LeftConversion, left, type, scope);
        }

        /// <summary>The conversion that an operator applies to a part of its operands, or nothing.</summary>
        internal Expr ApplyConversion(BoundExpression? conversion, Expr value, TypeSymbol source, Scope scope)
            => conversion is BoundConversion { Operand: BoundValuePlaceholder } node ? Convert(node, value, source, scope.Substitute(node.Type)) : value;

        /// <summary>Applies an operator to the content of a nullable value. The result is null when this value is, or <paramref name="other"/>.</summary>
        internal Expr Lift(Expr operand, TypeSymbol type, Func<Expr, Expr> apply, Expr? other = null)
        {
            var (sort, none, some, _) = GetNullable(type);
            var isNull = other is null ? Expr.Equal(operand, none) : Expr.Or(Expr.Equal(operand, none), Expr.Equal(other, none));
            return Expr.If(isNull, none, Expr.Apply(some, sort, apply(GetNullableValue(operand, type))));
        }

        internal Expr GetNullableValue(Expr value, TypeSymbol type) => Expr.Apply(GetNullable(type).Value.Name, GetNullable(type).Value.Sort, value);

        internal Scope BindConditionalReceiver(BoundConditionalAccess node, Scope scope)
        {
            var value = Translate(node.Receiver, scope);
            var type = scope.Substitute(node.Receiver.Type!);
            return scope with { ConditionalReceiver = type.IsNullableType() ? GetNullableValue(value, type) : value };
        }

        /// <summary>The operator <c>?.</c> gives a nullable value, even when the member does not.</summary>
        internal Expr WrapNullable(Expr value, TypeSymbol type)
            => type.IsNullableType() && value.Sort != GetSort(type) ? Expr.Apply(GetNullable(type).Some, GetSort(type), value) : value;

        private Expr TranslateConditionalAccess(BoundConditionalAccess node, Scope scope)
        {
            var type = scope.Substitute(node.Type);
            var value = WrapNullable(Translate(node.AccessExpression, BindConditionalReceiver(node, scope)), type);

            var isNull = Expr.Equal(Translate(node.Receiver, scope), GetNull(scope.Substitute(node.Receiver.Type!)) ?? throw Unsupported(node, "this '?.' operator"));
            return Expr.If(isNull, GetNull(type) ?? throw Unsupported(node, "this '?.' operator"), value);
        }

        /// <summary>A copy of a record, with other values for some components.</summary>
        private Expr TranslateWith(BoundWithExpression node, Scope scope)
        {
            if (scope.Substitute(node.Type) is not NamedTypeSymbol { IsSealed: true } type || !_contracts.IsDatatype(type))
                throw Unsupported(node, "a 'with' expression that does not copy a closed record");

            var receiver = Translate(node.Receiver, scope);
            var components = _contracts.GetComponents(type);
            var values = components.SelectAsArray(c => GetComponent(receiver, c));
            foreach (var initializer in node.InitializerExpression.Initializers)
            {
                int index = initializer is BoundAssignmentOperator { Left: BoundObjectInitializerMember { MemberSymbol: PropertySymbol property } } ? components.Select(c => c.Name).ToImmutableArray().IndexOf(property.Name) : -1;
                if (index < 0)
                    throw Unsupported(initializer, "this initializer");

                values = values.SetItem(index, Translate(((BoundAssignmentOperator)initializer).Right, scope));
            }

            return Construct(type, values);
        }

        /// <summary>The components of a value, for an assignment like <c>(x, y) = value</c>.</summary>
        internal ImmutableArray<Expr> Deconstruct(BoundExpression node, Expr value, TypeSymbol type, bool isTuple)
        {
            if (isTuple && type.IsTupleType)
                return GetTuple(type).Items.SelectAsArray(i => Expr.Apply(i.Name, i.Sort, value));

            return _contracts.IsDatatype(type) ? _contracts.GetComponents((NamedTypeSymbol)type).SelectAsArray(c => GetComponent(value, c)) : throw Unsupported(node, "this deconstruction");
        }

        /// <summary>The part of the value that the last match has given to a variable.</summary>
        internal Expr? TakePatternVariable(LocalSymbol local)
            => _patternVariables.TryGetValue(local, out var value) && _patternVariables.Remove(local) ? value : null;

        /// <summary>The value of <c>default</c>, which the code cannot create for a union: its type excludes the empty value.</summary>
        private Expr GetCreatedDefaultValue(BoundExpression node, TypeSymbol type)
            => ContainsUnion(type) ? throw Unsupported(node, $"the default value of '{GetTypeName(type)}', which contains the empty value of a union,") : GetDefaultValue(type, node.Syntax);

        private Expr TranslateConversion(BoundConversion node, Scope scope)
        {
            if (node.Conversion.IsUnion)
                return ConvertToUnion(node, scope);

            if (node.Operand is { ConstantValueOpt.IsNull: true })
                return GetDefaultValue(scope.Substitute(node.Type), node.Syntax);

            // The placeholder of a target typed expression has no value of its own.
            if (node.Conversion.Kind is ConversionKind.DefaultLiteral)
                return GetCreatedDefaultValue(node, scope.Substitute(node.Type));

            return Convert(node, Translate(node.Operand, scope), scope.Substitute(node.Operand.Type ?? node.Type), scope.Substitute(node.Type));
        }

        /// <summary>The value after a conversion, whose validity is checked separately.</summary>
        internal Expr Convert(BoundConversion node, Expr operand, TypeSymbol source, TypeSymbol target)
        {
            if (IsSpan(target))
            {
                // The elements of a span that is seen with another type would have another type.
                var element = source is ArrayTypeSymbol { IsSZArray: true } array ? array.ElementType : IsSpan(source) ? GetSpanElementType(source).Type : null;
                if (element is null || !element.Equals(GetSpanElementType(target).Type, TypeCompareKind.AllIgnoreOptions))
                    throw Unsupported(node, $"the conversion from '{GetTypeName(source)}' to '{GetTypeName(target)}'");

                return operand.Sort == Span ? operand : SpanOf(operand);
            }

            // The content of a nullable value is converted like any other value.
            if (target.IsNullableType() && !source.Equals(target, TypeCompareKind.AllIgnoreOptions) && operand.Sort != Ref)
            {
                var (targetSort, none, some, _) = GetNullable(target);
                if (!source.IsNullableType())
                    return Expr.Apply(some, targetSort, Convert(node, operand, source, target.GetNullableUnderlyingType()));

                var content = GetNullableValue(operand, source);
                var converted = Convert(node, content, source.GetNullableUnderlyingType(), target.GetNullableUnderlyingType());
                return ReferenceEquals(converted, content)
                    ? operand
                    : Expr.If(Expr.Equal(operand, GetNullable(source).None), none, Expr.Apply(some, targetSort, converted));
            }

            if (source.IsNullableType() && IsScalar(target))
                return Convert(node, GetNullableValue(operand, source), source.GetNullableUnderlyingType(), target);

            // The components have the sort of the source, so that the tuples can have the same sort too.
            if (source.IsTupleType && target.IsTupleType && !source.Equals(target, TypeCompareKind.AllIgnoreOptions))
            {
                if (hasUserDefined(node.Conversion))
                    throw Unsupported(node, "a user-defined conversion");

                var components = GetTupleComponents(operand, source).Zip(GetTupleTypes(target), (c, t) => Convert(node, c.Value, c.Type, t));
                return Expr.Apply(GetTuple(target).Constructor, GetSort(target, node.Syntax), [.. components]);
            }

            var sort = GetSort(target, node.Syntax);
            if (node.Conversion.IsUserDefined && !(source.Equals(_contracts.IntegerType) || target.Equals(_contracts.IntegerType)))
                throw Unsupported(node, "a user-defined conversion");

            if (sort == Floating && operand.Sort == Floating)
                return source.SpecialType == SpecialType.System_Double && target.SpecialType == SpecialType.System_Single ? Expr.Apply("float.to_single<Floating>", Floating, operand) : operand;

            if (sort == Floating && operand.Sort == Sort.Int && GetRange(source) is not null)
                return Expr.Apply("float.of_int<Floating>", Floating, GetFormat(target), operand);

            if (operand.Sort == Floating && GetRange(target) is not null)
                return TruncateFloating(operand);

            if (operand.Sort == sort)
            {
                return IsTruncating(source, target) && IsUnchecked(node.Syntax) ? Wrap(operand, target) : operand;
            }

            if (sort == Sort.Real && operand.Sort == Sort.Int && IsInteger(source))
                return ToDecimal(operand);

            if (source.SpecialType == SpecialType.System_Decimal && sort == Sort.Int && IsInteger(target))
                return Truncate(operand);

            if (source.IsNullableType() && sort == GetNullable(source).Value.Sort)
                return Expr.Apply(GetNullable(source).Value.Name, sort, operand);

            throw Unsupported(node, $"the conversion from '{GetTypeName(source)}' to '{GetTypeName(target)}'");

            bool hasUserDefined(Conversion conversion)
                => conversion.IsUserDefined
                    ? conversion.Method is not { } method || !_contracts.IsIntrinsic(method)
                    : !conversion.UnderlyingConversions.IsDefaultOrEmpty && conversion.UnderlyingConversions.Any(hasUserDefined);
        }

        private static ImmutableArray<TypeSymbol> GetTupleTypes(TypeSymbol tuple) => ((NamedTypeSymbol)tuple).TupleElementTypesWithAnnotations.SelectAsArray(t => t.Type);

        internal ImmutableArray<(Expr Value, TypeSymbol Type)> GetTupleComponents(Expr value, TypeSymbol type)
            => GetTuple(type).Items.ZipAsArray(GetTupleTypes(type), (i, t) => ((Expr)Expr.Apply(i.Name, i.Sort, value), t));

        /// <summary>A number, a boolean, a character or an enumeration.</summary>
        private static bool IsScalar(TypeSymbol type) => GetRange(type) is not null || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Decimal || IsFloating(type);

        /// <summary>The integer part of a <c>decimal</c>, toward zero.</summary>
        internal static Expr Truncate(Expr value) => Expr.Apply("decimal.truncate<Real>", Sort.Int, value);

        internal static Expr ToDecimal(Expr integer) => Expr.Apply("decimal.of_int<Real>", Sort.Real, integer);

        private bool IsInteger(TypeSymbol type) => GetRange(type) is not null || type.Equals(_contracts.IntegerType);

        /// <summary>Some values of the source type do not exist in the target type.</summary>
        internal static bool IsTruncating(TypeSymbol source, TypeSymbol target)
            => GetRange(target) is { } to && (GetRange(source) is not { } from || from.Low < to.Low || from.High > to.High);

        #endregion

        #region Patterns

        /// <summary>The condition of <c>is</c>: the object is not null, and it has the type.</summary>
        internal Expr IsOfType(Expr value, TypeSymbol source, TypeSymbol target, SyntaxNode? syntax)
        {
            if (_contracts.GetDatatype(target) is { } datatype)
            {
                if (value.Sort != GetDatatypeSort(datatype))
                    throw new UnsupportedConstructException(syntax, "this type test");

                return target.Equals(datatype, TypeCompareKind.AllIgnoreOptions)
                    ? Expr.Not(Expr.Equal(value, GetNullOfDatatype(datatype)))
                    : IsConstructor(value, (NamedTypeSymbol)target);
            }

            if (value.Sort == Ref && IsReference(target) && target.TypeKind != TypeKind.Delegate)
                return IsInstance(value, target);

            // A union is a struct, even when it is empty.
            if (source.Equals(target, TypeCompareKind.AllIgnoreOptions))
                return GetNull(target) is { } none && !IsUnion(target) ? Expr.Not(Expr.Equal(value, none)) : Expr.True;

            if (source.IsNullableType() && source.GetNullableUnderlyingType().Equals(target, TypeCompareKind.AllIgnoreOptions))
                return Expr.Not(Expr.Equal(value, GetNullable(source).None));

            throw new UnsupportedConstructException(syntax, "this type test");
        }

        /// <summary>
        /// The condition under which a pattern matches. The variables of the pattern get the parts of the value. With
        /// <paramref name="isContent"/>, the value is the content of a union that the pattern tests.
        /// </summary>
        internal Expr Match(Expr value, TypeSymbol type, BoundPattern pattern, Scope scope, bool isContent = false)
        {
            // A pattern on a union tests its content: only the unions that the logic represents have one. On U?, it would test
            // the content of the content.
            if (pattern.IsUnionMatching && !isContent)
            {
                if (!IsUnion(type))
                    throw Unsupported(pattern, $"a pattern on '{GetTypeName(type)}', which tests the content of a union");

                return MatchUnion(value, type, pattern, scope);
            }

            // These patterns look at the content of a nullable value, and null does not match them.
            if (type.IsNullableType() && pattern is BoundConstantPattern { ConstantValue.IsNull: false } or BoundRelationalPattern)
                return Expr.And(Expr.Not(Expr.Equal(value, GetNullable(type).None)), Match(GetNullableValue(value, type), type.GetNullableUnderlyingType(), pattern, scope));

            switch (pattern)
            {
                case BoundDiscardPattern:
                    return Expr.True;

                case BoundConstantPattern constant:
                    return constant.ConstantValue.IsNull
                        ? Expr.Equal(value, GetNull(type) ?? throw Unsupported(pattern, "this pattern"))
                        // The pattern NaN is the only one that is not the operator '=='.
                        : IsFloating(constant.Value.Type!) && double.IsNaN(constant.ConstantValue.DoubleValue) ? Expr.Equal(GetKind(Unwrap(constant.Value)), Expr.Int(2))
                        : AreEqual(Unwrap(constant.Value), Translate(constant.Value, scope), pattern);

                case BoundRelationalPattern relational:
                    return ApplyBinary(pattern, relational.Relation, Unwrap(relational.Value), Translate(relational.Value, scope), scope.Substitute(relational.Value.Type!), scope.Substitute(relational.Value.Type!), scope.IsCompiled);

                case BoundNegatedPattern negated:
                    return Expr.Not(Match(value, type, negated.Negated, scope));

                case BoundBinaryPattern binary:
                    var left = Match(value, type, binary.Left, scope);
                    return binary.Disjunction ? Expr.Or(left, Match(value, type, binary.Right, scope)) : Expr.And(left, Match(value, type, binary.Right, scope));

                case BoundTypePattern typePattern:
                    return IsOfType(value, type, scope.Substitute(typePattern.DeclaredType.Type), pattern.Syntax);

                case BoundDeclarationPattern declaration:
                    Bind(declaration.Variable, value, scope.Substitute(declaration.DeclaredType.Type));
                    return declaration.IsVar ? Expr.True : IsOfType(value, type, scope.Substitute(declaration.DeclaredType.Type), pattern.Syntax);

                case BoundRecursivePattern recursive:
                    var narrowed = scope.Substitute(recursive.NarrowedType);
                    var conditions = new List<Expr>
                    {
                        recursive.DeclaredType is { } declared
                            ? IsOfType(value, type, scope.Substitute(declared.Type), pattern.Syntax)
                            : GetNull(type) is { } none && !IsUnion(type) ? Expr.Not(Expr.Equal(value, none)) : Expr.True,
                    };
                    Bind(recursive.Variable, value, narrowed);
                    if (!recursive.Deconstruction.IsDefaultOrEmpty)
                    {
                        var parts = GetParts(recursive, value, narrowed);
                        conditions.AddRange(recursive.Deconstruction.Select((p, i) => Match(parts[i].Value, parts[i].Type, p.Pattern, scope)));
                    }

                    if (!recursive.Properties.IsDefaultOrEmpty)
                    {
                        if (IsUnion(type))
                            throw Unsupported(pattern, "a property pattern on a union");

                        foreach (var property in recursive.Properties)
                        {
                            if (property.Member is not { Receiver: null, Symbol: { } symbol } member)
                                throw Unsupported(pattern, "a nested property in a pattern");

                            var part = symbol switch
                            {
                                FieldSymbol field when value.Sort == Ref => ReadField(scope.Heap, value, field, scope.Substitute(member.Type), pattern.Syntax),
                                PropertySymbol p when GetIntrinsicProperty(value, p, narrowed) is { } intrinsic => intrinsic,
                                PropertySymbol p when _contracts.GetStoredField(p) is { } field => ReadField(scope.Heap, value, field, scope.Substitute(member.Type), pattern.Syntax),
                                PropertySymbol { GetMethod: { } getter } when _contracts.IsPure(getter) && _contracts.GetContract(getter).Requires.IsEmpty => Call(pattern.Syntax, scope.Substitute(getter), value, [], scope),
                                _ => throw Unsupported(pattern, "this member in a pattern"),
                            };
                            conditions.Add(Match(part, scope.Substitute(member.Type), property.Pattern, scope));
                        }
                    }

                    return Expr.And(conditions);

                default:
                    throw Unsupported(pattern, "this pattern");
            }

            Expr Unwrap(BoundExpression constant)
                => value.Sort == GetSort(scope.Substitute(constant.Type!), constant.Syntax) ? value : throw Unsupported(pattern, "this pattern");

            void Bind(Symbol? variable, Expr part, TypeSymbol target)
            {
                if (variable is null)
                    return;

                // The pattern matches a nullable value that is not null: the variable has its content.
                var sort = GetSort(target, pattern.Syntax);
                if (type.IsNullableType() && ReferenceEquals(part, value) && part.Sort != sort)
                    part = GetNullableValue(part, type);

                if (part.Sort != sort)
                    throw Unsupported(pattern, "this pattern");

                _patternVariables[variable] = part;
            }
        }

        private ImmutableArray<(Expr Value, TypeSymbol Type)> GetParts(BoundRecursivePattern pattern, Expr value, TypeSymbol type)
        {
            if (type.IsTupleType)
            {
                var items = GetTuple(type).Items;
                return ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations.SelectAsArray((t, i) => (Expr.Apply(items[i].Name, items[i].Sort, value), t.Type));
            }

            if (_contracts.IsDatatype(type) && (pattern.DeconstructMethod is not { } deconstruct || _contracts.IsPositionalDeconstruct(deconstruct)))
                return _contracts.GetComponents((NamedTypeSymbol)type).SelectAsArray(c => (GetComponent(value, c), c.Type));

            throw Unsupported(pattern, "a deconstruction that is not the one of a tuple or of a closed record");
        }

        private Expr TranslateSwitch(BoundSwitchExpression node, Scope scope)
        {
            var value = Translate(node.Expression, scope);
            var type = scope.Substitute(node.Expression.Type!);
            var result = new List<(Expr Condition, Expr Value)>();
            foreach (var arm in node.SwitchArms)
            {
                var condition = Match(value, type, arm.Pattern, scope);
                if (arm.WhenClause is not null)
                    condition = Expr.And(condition, Translate(arm.WhenClause, scope));

                result.Add((condition, Translate(arm.Value, scope)));
            }

            // The switch is proven exhaustive, so that the last case is the one that remains.
            var last = result[^1].Value;
            for (int i = result.Count - 2; i >= 0; i--)
                last = Expr.If(result[i].Condition, result[i].Value, last);

            return last;
        }

        #endregion

        #region Specifications

        private Expr TranslateCollection(BoundCollectionExpression node, Scope scope)
        {
            var type = scope.Substitute(node.Type);
            var kind = ContractManager.GetGhostCollection(type);
            if (kind == GhostCollectionKind.None)
                throw Unsupported(node, "this collection expression");

            var sort = GetSort(type, node.Syntax);
            var element = sort.Arguments[0];
            var result = GetDefaultValue(type, node.Syntax);
            bool isEmpty = true;
            foreach (var item in node.Elements)
            {
                if (item is BoundCollectionExpressionSpreadElement spread)
                {
                    var other = Translate(spread.Expression, scope);
                    if (other.Sort != sort || kind == GhostCollectionKind.Map)
                        throw Unsupported(node, "this spread element");

                    result = Expr.Apply(kind switch { GhostCollectionKind.Sequence => $"seq.concat<{element}>", GhostCollectionKind.Set => $"set.union<{element}>", _ => $"multiset.union<{element}>" }, sort, result, other);
                    continue;
                }

                if (kind == GhostCollectionKind.Map)
                    throw Unsupported(node, "an element in the collection expression of a map");

                var value = Translate((BoundExpression)item, scope);
                if (kind == GhostCollectionKind.Sequence)
                {
                    var unit = Expr.Apply($"seq.unit<{element}>", sort, value);
                    result = isEmpty ? unit : Expr.Apply($"seq.concat<{element}>", sort, result, unit);
                }
                else
                {
                    result = Expr.Apply(kind == GhostCollectionKind.Set ? $"set.add<{element}>" : $"multiset.add<{element}>", sort, result, value);
                }

                isEmpty = false;
            }

            return result;
        }

        private Expr TranslateContent(BoundExpression node, ContractContent content, Scope scope)
        {
            switch (content)
            {
                case QuantifierContent quantifier:
                    return TranslateQuantifier(node, quantifier, scope);

                case OldContent old:
                    return Translate(old.Expression, GetOldScope(old, scope));

                case MembershipContent membership:
                    var element = Translate(membership.Element, scope);
                    var collection = Translate(membership.Collection, scope);
                    return IsIn(element, collection);

                case EqualityContent equality:
                    var result = AreEqual(Translate(equality.Left, scope), Translate(equality.Right, scope), node);
                    return equality.IsNegated ? Expr.Not(result) : result;

                case SliceContent slice:
                    return TranslateSlice(slice, scope);

                case MapUpdateContent update:
                    var map = Translate(update.Map, scope);
                    foreach (var (key, value) in update.Entries)
                        map = Expr.Apply($"map.update<{map.Sort.Arguments[0]},{map.Sort.Arguments[1]}>", map.Sort, map, Translate(key, scope), Translate(value, scope));

                    return map;

                default:
                    throw ExceptionUtilities.UnexpectedValue(content);
            }
        }

        /// <summary>The state of a label that the execution has not reached is arbitrary, so that nothing can be proven from it.</summary>
        internal static Scope GetOldScope(OldContent old, Scope scope)
        {
            if (old.Label is null)
                return scope.ToOld();

            // The variables of the contracts are not a part of the state.
            return scope.Labels.TryGetValue(old.Label, out var state)
                ? scope with { Heap = state.Heap, Variables = scope.Variables.SetItems(state.Variables) }
                : throw Unsupported(old.Expression, "a reference to a label that comes later");
        }

        internal static Expr IsIn(Expr element, Expr collection) => collection.Sort.Name switch
        {
            "Seq" => Expr.Apply($"seq.contains<{element.Sort}>", Sort.Bool, collection, element),
            "Multiset" => Expr.Int(0) < Expr.Apply($"multiset.at<{element.Sort}>", Sort.Int, collection, element),
            "Map" => Contains(MapKeys(collection), element),
            _ => Contains(collection, element),
        };

        /// <summary>The sequence of the elements of a sequence, of an array or of a span.</summary>
        internal Expr ToSequence(BoundExpression node, Expr value, Scope scope)
            => value.Sort == Span ? SpanElements(scope.Heap, value, scope.Substitute(node.Type!), node.Syntax)
                : scope.Substitute(node.Type!) is ArrayTypeSymbol array ? ArrayElements(scope.Heap, value, GetSort(array.ElementType, node.Syntax)) : value;

        private Expr TranslateSlice(SliceContent slice, Scope scope)
        {
            var sequence = ToSequence(slice.Receiver, Translate(slice.Receiver, scope), scope);
            var element = sequence.Sort.Arguments[0];
            if (slice.End is not null)
                sequence = Expr.Apply($"seq.take<{element}>", sequence.Sort, sequence, Translate(slice.End, scope));

            return slice.Start is null ? sequence : Expr.Apply($"seq.drop<{element}>", sequence.Sort, sequence, Translate(slice.Start, scope));
        }

        /// <summary>Gives a value to the variables of a quantifier, with the condition that restricts them.</summary>
        internal (Scope Scope, ImmutableArray<Variable> Variables, ImmutableArray<Expr> Guards) BindVariables(ImmutableArray<BoundQuantifierVariable> variables, Scope scope)
        {
            var bound = ImmutableArray.CreateBuilder<Variable>();
            var guards = ImmutableArray.CreateBuilder<Expr>();
            foreach (var variable in variables)
            {
                var symbol = variable.Symbol;
                var type = scope.Substitute(symbol.TypeWithAnnotations);
                if (variable.Collection is { } expression)
                {
                    var collection = Translate(expression, scope);
                    if (collection.Sort.Name == "Seq" || expression.Type is ArrayTypeSymbol)
                    {
                        // The elements are found by their index, which appears in the facts about the sequence.
                        collection = ToSequence(expression, collection, scope);
                        var index = CreateBoundVariable(symbol.Name, Sort.Int);
                        bound.Add(index);
                        guards.Add(Expr.And(Expr.Int(0) <= index, index < SequenceLength(collection)));
                        scope = scope.With(symbol, SequenceItem(collection, index));
                        continue;
                    }

                    var element = CreateBoundVariable(symbol.Name, collection.Sort.Arguments[0]);
                    bound.Add(element);
                    guards.Add(IsIn(element, collection));
                    scope = scope.With(symbol, element);
                    continue;
                }

                var value = CreateBoundVariable(symbol.Name, GetSort(type.Type));
                bound.Add(value);
                if (variable.End is not null)
                    guards.Add(Expr.And(variable.Start is null ? Expr.Int(0) <= value : Translate(variable.Start, scope) <= value, value < Translate(variable.End, scope)));
                else
                    guards.Add(GetFacts(value, type, scope.Heap));

                scope = scope.With(symbol, value);
            }

            return (scope, bound.ToImmutable(), guards.ToImmutable());
        }

        private Expr TranslateQuantifier(BoundExpression node, QuantifierContent quantifier, Scope scope)
        {
            var (inner, variables, guards) = BindVariables(quantifier.Variables, scope);
            var body = Translate(quantifier.Body, inner);
            if (quantifier.Kind is SyntaxKind.ForAllExpression or SyntaxKind.ExistsExpression)
            {
                var guard = Expr.And(guards);
                bool isForAll = quantifier.Kind == SyntaxKind.ForAllExpression;
                var formula = isForAll ? Expr.Implies(guard, body) : Expr.And(guard, body);
                var triggers = quantifier.Triggers.IsEmpty
                    ? TriggerFinder.Find(variables, formula)
                    : quantifier.Triggers.SelectAsArray(t => t.SelectAsArray(e => Translate(e, inner)));
                if (triggers.IsEmpty && formula is not Literal)
                    QuantifiersWithoutTrigger.Add(node.Syntax);

                return MentionSpans(isForAll ? Expr.ForAll(variables, formula, triggers) : Expr.Exists(variables, formula, triggers));
            }

            if (quantifier.Variables.Any(v => !v.IsRange))
                throw Unsupported(node, "a comprehension that is not over a range");

            // A comprehension over two variables is a comprehension of comprehensions.
            for (int i = variables.Length - 1; i >= 0; i--)
            {
                var kind = quantifier.Kind == SyntaxKind.CountExpression && i < variables.Length - 1 ? SyntaxKind.SumExpression : quantifier.Kind;
                var range = (Application)guards[i];
                var low = ((Application)range.Arguments[0]).Arguments[0];
                var high = ((Application)range.Arguments[1]).Arguments[1];
                body = GetComprehension(kind, variables[i], low, high, body);
            }

            return body;
        }

        #endregion
    }

    /// <summary>Chooses the terms that make the solver instantiate a quantifier.</summary>
    internal static class TriggerFinder
    {
        /// <summary>
        /// The smallest calls that contain every variable are alternatives. Without such a call, one trigger is made of several
        /// ones. The result is empty when a variable only appears in the operators of the logic.
        /// </summary>
        internal static ImmutableArray<ImmutableArray<Expr>> Find(ImmutableArray<Variable> variables, Expr body)
        {
            var candidates = new List<(Expr Term, ImmutableHashSet<Variable> Variables)>();
            Collect(body, ImmutableHashSet<Variable>.Empty);

            // The variables of an inner quantifier do not exist outside of it.
            var complete = candidates.Where(c => c.Variables.Count == variables.Length).ToImmutableArray();
            if (!complete.IsEmpty)
                return complete.SelectAsArray(c => ImmutableArray.Create(c.Term));

            var trigger = ImmutableArray.CreateBuilder<Expr>();
            var missing = variables.ToImmutableHashSet();
            foreach (var (term, covered) in candidates.OrderByDescending(c => c.Variables.Count))
            {
                if (missing.Overlaps(covered))
                {
                    trigger.Add(term);
                    missing = missing.Except(covered);
                }
            }

            return missing.IsEmpty ? [trigger.ToImmutable()] : [];

            // Returns the variables of the expression, and whether it can be a part of a trigger.
            (ImmutableHashSet<Variable> Variables, bool IsPattern, bool HasCandidate) Collect(Expr expression, ImmutableHashSet<Variable> hidden)
            {
                switch (expression)
                {
                    case Variable variable:
                        return (variables.Contains(variable) ? [variable] : [], !hidden.Contains(variable), false);

                    case Quantifier quantifier:
                        var body = Collect(quantifier.Body, hidden.Union(quantifier.Variables));
                        return (body.Variables, false, body.HasCandidate);

                    case Application application:
                        var arguments = application.Arguments.Select(a => Collect(a, hidden)).ToList();
                        var used = arguments.Aggregate(ImmutableHashSet<Variable>.Empty, (set, a) => set.Union(a.Variables));
                        bool isOperator = IsOperator(application.Function);
                        bool isPattern = arguments.All(a => a.IsPattern) && (!isOperator || used.IsEmpty);

                        // A smaller call with the same variables is found in more places.
                        bool hasCandidate = arguments.Any(a => a.HasCandidate && a.Variables.Count == used.Count);
                        if (isPattern && !used.IsEmpty && !hasCandidate && !IsConstructor(application.Function))
                        {
                            if (!candidates.Any(c => c.Term.Equals(application)))
                                candidates.Add((application, used));

                            hasCandidate = true;
                        }

                        return (used, isPattern, hasCandidate);

                    default:
                        return ([], true, false);
                }
            }
        }

        private static bool IsOperator(string function)
            => function is "+" or "-" or "*" or "<" or "<=" or "=" or "=>" or "and" or "or" or "not" or "ite" or "int.div" or "int.rem" or "int.wrap"
                or "/" or "decimal.round<Real>" or "decimal.negate<Real>";

        /// <summary>These terms never appear alone, so that they say nothing about the use of a variable.</summary>
        private static bool IsConstructor(string function) => function == "element" || function.StartsWith("box<", StringComparison.Ordinal);
    }
}
