// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.PooledObjects;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp
{
    internal sealed partial class LocalRewriter
    {
        /// <summary>The contracts and the ghost code are erased.</summary>
        public override BoundNode VisitContractStatement(BoundContractStatement node)
            => new BoundBlock(node.Syntax, locals: [], statements: []) { WasCompilerGenerated = true };

        /// <summary>The contract of a partial method mentions the parameters of its definition.</summary>
        private BoundParameter ReplaceParameterOfContract(BoundParameter node)
            => node.ParameterSymbol.ContainingSymbol is SourceOrdinaryMethodSymbol { PartialImplementationPart: { } implementation }
                ? node.Update(implementation.Parameters[node.ParameterSymbol.Ordinal], node.Type)
                : node;

        /// <summary>
        /// The variables of the quantifiers are temporaries: a guard is outside of the body, so that the debugger has no position for
        /// its variables.
        /// </summary>
        private Dictionary<LocalSymbol, LocalSymbol>? _quantifierVariables;

        public override BoundNode VisitLocal(BoundLocal node)
            => _quantifierVariables is object && _quantifierVariables.TryGetValue(node.LocalSymbol, out var local) ? _factory.Local(local) : node;

        /// <summary>
        /// A quantifier over ranges is a loop for each variable, that stops as soon as the result is known.
        /// The other expressions only exist in ghost code.
        /// </summary>
        public override BoundNode VisitContractExpression(BoundContractExpression node)
        {
            if (node.Content is not QuantifierContent quantifier)
                throw ExceptionUtilities.UnexpectedValue(node.Content);

            _needsSpilling = true;
            var kind = quantifier.Kind;
            var boolean = _factory.SpecialType(SpecialType.System_Boolean);

            var locals = ArrayBuilder<LocalSymbol>.GetInstance();
            var statements = ArrayBuilder<BoundStatement>.GetInstance();
            var exit = _factory.GenerateLabel("quantifierExit");

            var result = declare(node.Type);
            var found = kind is SyntaxKind.MinExpression or SyntaxKind.MaxExpression ? declare(boolean) : null;
            statements.Add(_factory.Assignment(result, kind == SyntaxKind.ForAllExpression ? _factory.Literal(true) : _factory.Default(node.Type)));
            if (found is object)
                statements.Add(_factory.Assignment(found, _factory.Literal(false)));

            addLoops(0);
            statements.Add(_factory.Label(exit));
            if (found is object)
            {
                // The verifier proves that the range is not empty. This protects the callers that are not verified.
                statements.Add(_factory.If(_factory.Not(found), _factory.Throw(_factory.New(WellKnownMember.System_InvalidOperationException__ctor, []))));
            }

            return _factory.SpillSequence(locals.ToImmutableAndFree(), statements.ToImmutableAndFree(), result);

            BoundLocal declare(TypeSymbol type)
            {
                var local = _factory.SynthesizedLocal(type, node.Syntax);
                locals.Add(local);
                return _factory.Local(local);
            }

            void addLoops(int index)
            {
                if (index == quantifier.Variables.Length)
                {
                    addBody();
                    return;
                }

                var variable = quantifier.Variables[index];
                var type = variable.Symbol.Type;
                var value = declare(type);
                var end = declare(type);
                _quantifierVariables ??= new Dictionary<LocalSymbol, LocalSymbol>(ReferenceEqualityComparer.Instance);
                _quantifierVariables.Add(variable.Symbol, value.LocalSymbol);

                var test = _factory.GenerateLabel("quantifierTest");
                var start = _factory.GenerateLabel("quantifierStart");
                statements.Add(_factory.Assignment(value, variable.Start is null ? _factory.Default(type) : VisitExpression(variable.Start)));
                statements.Add(_factory.Assignment(end, VisitExpression(variable.End!)));
                statements.Add(_factory.Goto(test));
                statements.Add(_factory.Label(start));
                addLoops(index + 1);
                statements.Add(_factory.Assignment(value, operation(BinaryOperatorKind.Addition, value, one(type))));
                statements.Add(_factory.Label(test));
                statements.Add(_factory.ConditionalGoto(operation(BinaryOperatorKind.LessThan, value, end), start, jumpIfTrue: true));
            }

            void addBody()
            {
                var body = VisitExpression(quantifier.Body);
                switch (kind)
                {
                    case SyntaxKind.ForAllExpression:
                        statements.Add(_factory.Assignment(result, body));
                        statements.Add(_factory.ConditionalGoto(result, exit, jumpIfTrue: false));
                        break;

                    case SyntaxKind.ExistsExpression:
                        statements.Add(_factory.Assignment(result, body));
                        statements.Add(_factory.ConditionalGoto(result, exit, jumpIfTrue: true));
                        break;

                    case SyntaxKind.CountExpression:
                        statements.Add(_factory.If(body, _factory.Assignment(result, operation(BinaryOperatorKind.Addition, result, one(node.Type)))));
                        break;

                    case SyntaxKind.SumExpression:
                        statements.Add(_factory.Assignment(result, operation(BinaryOperatorKind.Addition, result, body)));
                        break;

                    default:
                        var next = declare(node.Type);
                        var comparison = kind == SyntaxKind.MinExpression
                            ? operation(BinaryOperatorKind.LessThan, next, result)
                            : operation(BinaryOperatorKind.LessThan, result, next);
                        statements.Add(_factory.Assignment(next, body));
                        statements.Add(_factory.If(
                            _factory.Binary(BinaryOperatorKind.LogicalBoolOr, boolean, _factory.Not(found!), comparison),
                            _factory.Block(_factory.Assignment(result, next), _factory.Assignment(found!, _factory.Literal(true)))));
                        break;
                }
            }

            // The binder only produces 'int', 'long' and 'integer' indexes, and the increment stays under the end of the range.
            BoundExpression operation(BinaryOperatorKind kind, BoundExpression left, BoundExpression right)
            {
                var type = left.Type!;
                var resultType = kind == BinaryOperatorKind.LessThan ? boolean : type;
                var operands = getOperandKind(type);
                if (operands != BinaryOperatorKind.Error)
                    return _factory.Binary(kind | operands, resultType, left, right);

                var name = kind == BinaryOperatorKind.LessThan ? WellKnownMemberNames.LessThanOperatorName : WellKnownMemberNames.AdditionOperatorName;
                var method = type.GetMembers(name).OfType<MethodSymbol>().First(m => m.Parameters.All(p => p.Type.Equals(type)));
                return _factory.StaticCall(method, [left, right]);
            }

            static BinaryOperatorKind getOperandKind(TypeSymbol type) => type.SpecialType switch
            {
                SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char or SpecialType.System_Int32 => BinaryOperatorKind.Int,
                SpecialType.System_UInt32 => BinaryOperatorKind.UInt,
                SpecialType.System_Int64 => BinaryOperatorKind.Long,
                SpecialType.System_UInt64 => BinaryOperatorKind.ULong,
                _ => BinaryOperatorKind.Error,
            };

            BoundExpression one(TypeSymbol type)
                => type.SpecialType switch
                {
                    SpecialType.System_Int32 => _factory.Literal(1),
                    SpecialType.System_Int64 => _factory.Literal(ConstantValue.Create(1L), type),
                    _ => _factory.StaticCall(type.GetMembers("get_One").OfType<MethodSymbol>().Single(), []),
                };
        }
    }
}
