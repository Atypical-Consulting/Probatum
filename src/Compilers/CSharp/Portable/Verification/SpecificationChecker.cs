// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>
    /// Visits the bound tree with the content of the contracts, which the other walkers do not see.
    /// </summary>
    internal abstract class ContractTreeWalker : BoundTreeWalkerWithStackGuardWithoutRecursionOnTheLeftOfBinaryOperator
    {
        public override BoundNode? VisitContractStatement(BoundContractStatement node)
        {
            VisitContent(node.Content);
            return null;
        }

        public override BoundNode? VisitContractExpression(BoundContractExpression node)
        {
            VisitContent(node.Content);
            return null;
        }

        public override BoundNode? VisitCollectionExpression(BoundCollectionExpression node)
        {
            // The way of building the collection does not matter: a collection expression is a value.
            foreach (var element in node.Elements)
                Visit(element is BoundCollectionExpressionSpreadElement spread ? spread.Expression : element);

            return null;
        }

        public override BoundNode? VisitWithExpression(BoundWithExpression node)
        {
            // The components that change are the ones of the copy: nothing is written.
            Visit(node.Receiver);
            foreach (var initializer in node.InitializerExpression.Initializers)
                Visit(initializer is BoundAssignmentOperator assignment ? assignment.Right : initializer);

            return null;
        }

        public override BoundNode? VisitInterpolatedString(BoundInterpolatedString node)
        {
            // The calls that build the text are not a part of the program.
            foreach (var (value, _) in GetHoles(node))
                Visit(value);

            return null;
        }

        /// <summary>The expressions between the braces, without the calls that the binder has added around them.</summary>
        internal static ImmutableArray<(BoundExpression Value, InterpolationSyntax? Syntax)> GetHoles(BoundInterpolatedString node)
            => node.Parts.WhereAsArray(p => p.Syntax is not InterpolatedStringTextSyntax).SelectAsArray(p =>
                (p switch { BoundStringInsert insert => insert.Value, BoundCall { Arguments: [var value, ..] } => value, _ => p }, p.Syntax as InterpolationSyntax));

        private void VisitContent(ContractContent content)
        {
            foreach (var child in content.GetChildren())
                Visit(child);
        }
    }

    /// <summary>Collects the local variables that the contracts mention.</summary>
    internal sealed class LocalUseWalker(HashSet<LocalSymbol> locals) : ContractTreeWalker
    {
        private readonly HashSet<LocalSymbol> _locals = locals;

        public override BoundNode? VisitLocal(BoundLocal node)
        {
            _locals.Add(node.LocalSymbol);
            return null;
        }
    }

    /// <summary>
    /// The rules that an expression of a specification must satisfy before any proof: no effect, no impure call, and no
    /// member that the callers cannot see.
    /// </summary>
    internal sealed class SpecificationChecker : ContractTreeWalker
    {
        private readonly ContractManager _contracts;
        private readonly MethodSymbol? _owner;
        private readonly bool _checkVisibility;
        private readonly BindingDiagnosticBag _diagnostics;

        private SpecificationChecker(ContractManager contracts, MethodSymbol? owner, bool checkVisibility, BindingDiagnosticBag diagnostics)
        {
            _contracts = contracts;
            _owner = owner;
            _checkVisibility = checkVisibility;
            _diagnostics = diagnostics;
        }

        /// <param name="owner">The member that the contract belongs to, or null for a contract that is not the one of a member.</param>
        /// <param name="checkVisibility">The callers of <paramref name="owner"/> must be able to see every member of the expression.</param>
        internal static void Check(ContractManager contracts, BoundNode node, MethodSymbol? owner, bool checkVisibility, BindingDiagnosticBag diagnostics)
            => new SpecificationChecker(contracts, owner, checkVisibility, diagnostics).Visit(node);

        public override BoundNode? VisitLocal(BoundLocal node)
        {
            if (node.LocalSymbol is ContractLocalSymbol { Kind: ContractLocalKind.Result } && _owner is object)
            {
                if (_owner.Parameters.Any(p => p.Name == node.LocalSymbol.Name))
                    _diagnostics.Add(VerificationDiagnostic.ResultIsAmbiguous, node.Syntax.Location);
                else if (!_contracts.GetResultType(_owner).HasType)
                    _diagnostics.Add(VerificationDiagnostic.ResultInVoidMethod, node.Syntax.Location);
            }

            return base.VisitLocal(node);
        }

        public override BoundNode? VisitCall(BoundCall node)
        {
            CheckPure(node, node.Method, node.Method);
            return base.VisitCall(node);
        }

        public override BoundNode? VisitPropertyAccess(BoundPropertyAccess node)
        {
            CheckProperty(node, node.PropertySymbol);
            return base.VisitPropertyAccess(node);
        }

        public override BoundNode? VisitIndexerAccess(BoundIndexerAccess node)
        {
            CheckProperty(node, node.Indexer);
            return base.VisitIndexerAccess(node);
        }

        public override BoundNode? VisitFieldAccess(BoundFieldAccess node)
        {
            CheckVisibility(node, node.FieldSymbol);
            return base.VisitFieldAccess(node);
        }

        public override BoundNode? VisitObjectCreationExpression(BoundObjectCreationExpression node)
        {
            // Two evaluations would give two objects. The values of a closed hierarchy of records have no identity.
            if (!_contracts.IsDatatype(node.Type) && !_contracts.IsIntrinsic(node.Constructor))
                _diagnostics.Add(VerificationDiagnostic.ImpureCallInContract, node.Syntax.Location, node.Constructor);

            return base.VisitObjectCreationExpression(node);
        }

        public override BoundNode? VisitAssignmentOperator(BoundAssignmentOperator node) => ReportWrite(node) ?? base.VisitAssignmentOperator(node);
        public override BoundNode? VisitDeconstructionAssignmentOperator(BoundDeconstructionAssignmentOperator node) => ReportWrite(node) ?? base.VisitDeconstructionAssignmentOperator(node);
        public override BoundNode? VisitCompoundAssignmentOperator(BoundCompoundAssignmentOperator node) => ReportWrite(node) ?? base.VisitCompoundAssignmentOperator(node);
        public override BoundNode? VisitNullCoalescingAssignmentOperator(BoundNullCoalescingAssignmentOperator node) => ReportWrite(node) ?? base.VisitNullCoalescingAssignmentOperator(node);
        public override BoundNode? VisitIncrementOperator(BoundIncrementOperator node) => ReportWrite(node) ?? base.VisitIncrementOperator(node);

        private BoundNode? ReportWrite(BoundExpression node)
        {
            _diagnostics.Add(VerificationDiagnostic.WriteInGhostContext, node.Syntax.Location);
            return null;
        }

        private void CheckProperty(BoundExpression node, PropertySymbol property)
        {
            if (property.GetOwnOrInheritedGetMethod() is { } getter)
                CheckPure(node, getter, property);
        }

        private void CheckPure(BoundExpression node, MethodSymbol method, Symbol symbol)
        {
            if (!_contracts.IsUsableInSpecification(node, method))
                _diagnostics.Add(VerificationDiagnostic.ImpureCallInContract, node.Syntax.Location, symbol);
            else
                CheckVisibility(node, symbol);
        }

        private void CheckVisibility(BoundExpression node, Symbol symbol)
        {
            if (_checkVisibility && _owner is object && !_contracts.IsIntrinsic(symbol) && !IsAtLeastAsVisibleAs(symbol, _owner))
                _diagnostics.Add(VerificationDiagnostic.ContractVisibilityViolation, node.Syntax.Location, symbol, _owner.AssociatedSymbol ?? _owner);
        }

        /// <summary>
        /// Every program that can call <paramref name="owner"/> can read <paramref name="symbol"/>. The binder has already
        /// checked that the owner itself can read it, so that nothing has to be known about a private owner.
        /// </summary>
        private static bool IsAtLeastAsVisibleAs(Symbol symbol, Symbol owner)
        {
            var (isPublic, inAssembly, inDerived) = getScopes(owner);
            var visible = getScopes(symbol);
            return (!isPublic || visible.IsPublic) && (!inAssembly || visible.InAssembly) && (!inDerived || visible.InDerived);

            static (bool IsPublic, bool InAssembly, bool InDerived) getScopes(Symbol symbol)
            {
                var result = (IsPublic: true, InAssembly: true, InDerived: true);
                for (var current = symbol; current is not (null or NamespaceSymbol); current = current.ContainingSymbol)
                {
                    var scopes = current.DeclaredAccessibility switch
                    {
                        Accessibility.Public or Accessibility.NotApplicable => (true, true, true),
                        Accessibility.ProtectedOrInternal => (false, true, true),
                        Accessibility.Internal => (false, true, false),
                        Accessibility.Protected => (false, false, true),
                        _ => (false, false, false),
                    };
                    result = (result.IsPublic & scopes.Item1, result.InAssembly & scopes.Item2, result.InDerived & scopes.Item3);
                }

                return result;
            }
        }
    }

    /// <summary>
    /// Finds what prevents a piece of code from being compiled: the ghost state, the mathematical types and the unbounded
    /// quantifiers. The statements that are ghost themselves do not count: they are erased.
    /// </summary>
    internal class GhostUseWalker : ContractTreeWalker
    {
        protected readonly ContractManager Contracts;

        internal GhostUseWalker(ContractManager contracts)
        {
            Contracts = contracts;
        }

        internal bool UsesGhostState { get; private set; }
        internal HashSet<MethodSymbol> PureCallees { get; } = new(ReferenceEqualityComparer.Instance);

        protected virtual void OnGhostUse(BoundNode node, object description) => UsesGhostState = true;

        protected virtual void OnUnboundedQuantifier(BoundNode node) => UsesGhostState = true;

        protected virtual bool IsGhostCallee(MethodSymbol method)
        {
            if (Contracts.IsPure(method))
                PureCallees.Add(method.OriginalDefinition);

            return Contracts.IsDeclaredGhost(method);
        }

        public override BoundNode? VisitContractStatement(BoundContractStatement node) => null;

        public override BoundNode? VisitContractExpression(BoundContractExpression node)
        {
            switch (node.Content)
            {
                case QuantifierContent quantifier:
                    if (quantifier.Variables.Any(v => !v.IsRange))
                        OnUnboundedQuantifier(node);

                    // A range can depend on the previous variables.
                    _quantifierDepth++;
                    foreach (var variable in quantifier.Variables)
                    {
                        Visit(variable.Start);
                        Visit(variable.End);
                    }

                    Visit(quantifier.Body);
                    _quantifierDepth--;
                    return null;

                default:
                    OnGhostUse(node, node.Syntax);
                    return null;
            }
        }

        private int _quantifierDepth;

        public override BoundNode? VisitLocal(BoundLocal node)
        {
            bool isQuantifierVariable = node.LocalSymbol is ContractLocalSymbol { Kind: ContractLocalKind.QuantifierVariable } && _quantifierDepth > 0;
            if (!isQuantifierVariable && Contracts.IsDeclaredGhost(node.LocalSymbol))
                OnGhostUse(node, node.LocalSymbol);

            return null;
        }

        public override BoundNode? VisitFieldAccess(BoundFieldAccess node)
        {
            if (Contracts.IsDeclaredGhost(node.FieldSymbol))
                OnGhostUse(node, node.FieldSymbol);

            return base.VisitFieldAccess(node);
        }

        public override BoundNode? VisitPropertyAccess(BoundPropertyAccess node)
        {
            VisitMember(node, node.PropertySymbol, node.PropertySymbol.GetMethod);
            return base.VisitPropertyAccess(node);
        }

        public override BoundNode? VisitIndexerAccess(BoundIndexerAccess node)
        {
            VisitMember(node, node.Indexer, node.Indexer.GetMethod);
            return base.VisitIndexerAccess(node);
        }

        public override BoundNode? VisitCall(BoundCall node)
        {
            VisitMember(node, node.Method, node.Method);
            return base.VisitCall(node);
        }

        public override BoundNode? VisitObjectCreationExpression(BoundObjectCreationExpression node)
        {
            VisitMember(node, node.Constructor, node.Constructor);
            return base.VisitObjectCreationExpression(node);
        }

        private void VisitMember(BoundNode node, Symbol symbol, MethodSymbol? method)
        {
            if (method is object && IsGhostCallee(method)
                || symbol.ContainingType is { } type && ContractManager.IsGhostType(type))
            {
                OnGhostUse(node, symbol);
            }
        }
    }

    /// <summary>
    /// The rules of the code that needs no proof to be rejected: ghost state in compiled code, writes in pure and ghost code,
    /// and loops that never terminate on purpose.
    /// </summary>
    internal sealed class BodyChecker : GhostUseWalker
    {
        private readonly MethodSymbol _method;
        private readonly BindingDiagnosticBag _diagnostics;
        private readonly bool _isPure;
        private readonly bool _isLemma;

        /// <summary>The code being visited is erased.</summary>
        private bool _isGhost;

        private BodyChecker(ContractManager contracts, MethodSymbol method, BindingDiagnosticBag diagnostics)
            : base(contracts)
        {
            _method = method;
            _diagnostics = diagnostics;
            _isPure = contracts.IsPure(method);
            _isLemma = (contracts.GetModifiers(method) & ContractModifiers.Lemma) != 0;
            _isGhost = contracts.IsGhost(method);
        }

        internal static void Check(ContractManager contracts, MethodSymbol method, BoundNode body, BindingDiagnosticBag diagnostics)
            => new BodyChecker(contracts, method, diagnostics).Visit(body);

        protected override void OnGhostUse(BoundNode node, object description)
        {
            if (!_isGhost)
                _diagnostics.Add(VerificationDiagnostic.GhostInCompiledCode, node.Syntax.Location, description);
        }

        protected override void OnUnboundedQuantifier(BoundNode node)
        {
            // The binder has already reported it outside of the pure members, which are ghost themselves in this case.
        }

        protected override bool IsGhostCallee(MethodSymbol method) => Contracts.IsGhost(method);

        public override BoundNode? VisitContractStatement(BoundContractStatement node)
        {
            switch (node.Content)
            {
                case GhostStatementContent { Statement: var statement }:
                    VisitGhost(statement);
                    break;

                case LoopContractContent loop:
                    if (loop.DecreasesStar is { } star && (_isPure || Contracts.GetContract(_method).DecreasesStar is null))
                        _diagnostics.Add(VerificationDiagnostic.DecreasesStarNotAllowed, star);

                    CheckSpecifications(loop);
                    break;

                case AssertContent assert:
                    CheckSpecification(assert.Condition);
                    VisitProof(assert.Proof);
                    break;

                case CalcContent calc:
                    CheckSpecification(calc.First);
                    foreach (var step in calc.Steps)
                    {
                        VisitProof(step.Hint);
                        CheckSpecification(step.Expression);
                    }

                    break;

                case ForAllStatementContent forAll:
                    foreach (var child in forAll.GetChildren())
                    {
                        if (child is BoundExpression expression)
                            CheckSpecification(expression);
                        else
                            VisitProof((BoundStatement)child);
                    }

                    break;

                default:
                    CheckSpecifications(node.Content);
                    break;
            }

            return null;
        }

        private void CheckSpecifications(ContractContent content)
        {
            foreach (var child in content.GetChildren())
                CheckSpecification(child);
        }

        private void CheckSpecification(BoundNode node)
            => SpecificationChecker.Check(Contracts, node, _method, checkVisibility: false, _diagnostics);

        private bool _isProof;

        private void VisitProof(BoundStatement? proof)
        {
            var outer = _isProof;
            _isProof = true;
            VisitGhost(proof);
            _isProof = outer;
        }

        private void VisitGhost(BoundStatement? statement)
        {
            var outer = _isGhost;
            _isGhost = true;
            Visit(statement);
            _isGhost = outer;
        }

        public override BoundNode? VisitContractExpression(BoundContractExpression node)
        {
            if (_isGhost)
            {
                CheckSpecification(node);
                return null;
            }

            return base.VisitContractExpression(node);
        }

        public override BoundNode? VisitCall(BoundCall node)
        {
            CheckCall(node, node.Method);
            return base.VisitCall(node);
        }

        private void CheckCall(BoundExpression node, MethodSymbol method)
        {
            if (Contracts.IsUsableInSpecification(node, method))
                return;

            if (_isPure)
                _diagnostics.Add(VerificationDiagnostic.ImpureCallInContract, node.Syntax.Location, method);
            else if (_isGhost && !Contracts.IsGhost(method))
                _diagnostics.Add(VerificationDiagnostic.WriteInGhostContext, node.Syntax.Location);
        }

        public override BoundNode? VisitAssignmentOperator(BoundAssignmentOperator node)
        {
            CheckWrite(node, node.Left);
            return base.VisitAssignmentOperator(node);
        }

        public override BoundNode? VisitCompoundAssignmentOperator(BoundCompoundAssignmentOperator node)
        {
            CheckWrite(node, node.Left);
            return base.VisitCompoundAssignmentOperator(node);
        }

        public override BoundNode? VisitNullCoalescingAssignmentOperator(BoundNullCoalescingAssignmentOperator node)
        {
            CheckWrite(node, node.LeftOperand);
            return base.VisitNullCoalescingAssignmentOperator(node);
        }

        public override BoundNode? VisitIncrementOperator(BoundIncrementOperator node)
        {
            CheckWrite(node, node.Operand);
            return base.VisitIncrementOperator(node);
        }

        public override BoundNode? VisitDeconstructionAssignmentOperator(BoundDeconstructionAssignmentOperator node)
        {
            foreach (var target in node.Left.Arguments)
                CheckWrite(node, target);

            return base.VisitDeconstructionAssignmentOperator(node);
        }

        private void CheckWrite(BoundExpression node, BoundExpression target)
        {
            switch (target)
            {
                case BoundTupleExpression tuple:
                    foreach (var element in tuple.Arguments)
                        CheckWrite(node, element);

                    return;

                case BoundLocal local:
                    // The compiled code must behave as if the ghost code did not exist.
                    if (_isGhost && !Contracts.IsGhost(_method) && !Contracts.IsDeclaredGhost(local.LocalSymbol) && !IsDeclaredInGhostCode(local.LocalSymbol))
                        _diagnostics.Add(VerificationDiagnostic.WriteInGhostContext, node.Syntax.Location);

                    return;

                case BoundParameter parameter:
                    if (_isGhost && !Contracts.IsGhost(_method))
                        _diagnostics.Add(VerificationDiagnostic.WriteInGhostContext, node.Syntax.Location);
                    else if (_isPure && parameter.ParameterSymbol.RefKind != RefKind.None)
                        _diagnostics.Add(VerificationDiagnostic.WriteInPureMethod, node.Syntax.Location);

                    return;

                case BoundDiscardExpression:
                    return;
            }

            if (_isPure)
                _diagnostics.Add(VerificationDiagnostic.WriteInPureMethod, node.Syntax.Location);
            else if (_isLemma || _isProof || _isGhost && !(target switch { BoundFieldAccess f => f.FieldSymbol, BoundPropertyAccess p => p.PropertySymbol, _ => (Symbol?)null } is { } state && Contracts.IsGhost(state)))
                _diagnostics.Add(VerificationDiagnostic.WriteInGhostContext, node.Syntax.Location);
        }

        /// <summary>A variable of a proof does not need the <c>ghost</c> modifier.</summary>
        private static bool IsDeclaredInGhostCode(LocalSymbol local)
        {
            if (!local.HasSourceLocation)
                return true;

            return local.GetDeclaratorSyntax().Ancestors().Any(a =>
                a is Syntax.BlockSyntax { Parent: Syntax.AssertStatementSyntax or Syntax.CalcStepSyntax or Syntax.ForAllStatementSyntax });
        }
    }
}
