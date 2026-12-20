// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.CodeAnalysis.CSharp
{
    internal sealed partial class LocalBinderFactory
    {
        // The contracts create their own scopes when they are bound (Binder.CreateContractCodeBinder).
        public override void VisitAssertStatement(AssertStatementSyntax node) { }
        public override void VisitAssumeStatement(AssumeStatementSyntax node) { }
        public override void VisitRevealStatement(RevealStatementSyntax node) { }
        public override void VisitCalcStatement(CalcStatementSyntax node) { }
        public override void VisitForAllStatement(ForAllStatementSyntax node) { }
        public override void VisitQuantifierExpression(QuantifierExpressionSyntax node) { }

        /// <summary>The initializer of a ghost variable is ghost code.</summary>
        private bool TryVisitGhostDeclaration(LocalDeclarationStatementSyntax node)
        {
            if (!node.Modifiers.Any(SyntaxKind.GhostKeyword) || (_enclosing.ContractContext & ContractContext.Ghost) != 0)
                return false;

            var binder = new ContractBinder(_enclosing, ContractContext.Ghost | ContractContext.Old);
            AddToMap(node, binder);
            Visit(node.Declaration, binder);
            return true;
        }

        /// <summary>Brings the variable of a <c>ghost index</c> clause into the scope of the body of the loop.</summary>
        private Binder AddGhostIndex(CommonForEachStatementSyntax node, Binder binder)
        {
            if (node is ForEachStatementSyntax forEach)
            {
                foreach (var clause in forEach.ContractClauses)
                {
                    if (clause is GhostIndexClauseSyntax index)
                    {
                        var type = TypeWithAnnotations.Create(binder.Compilation.GetSpecialType(SpecialType.System_Int32));
                        var symbol = new ContractLocalSymbol(ContractLocalKind.GhostIndex, _containingMemberOrLambda, index.Identifier.ValueText, type, index, index.Identifier);
                        binder = new ContractBinder(binder, locals: [symbol]);
                        AddToMap(index, binder);
                        break;
                    }
                }
            }

            return binder;
        }
    }

    internal abstract partial class ExpressionVariableFinder<TFieldOrLocalSymbol>
    {
        /// <summary>A variable declared in the body of a quantifier belongs to the quantifier.</summary>
        public override void VisitQuantifierExpression(QuantifierExpressionSyntax node) { }
    }
}
