// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;

namespace Microsoft.CodeAnalysis.CSharp
{
    /// <summary>
    /// The meaning of a <see cref="BoundContractStatement"/> or a <see cref="BoundContractExpression"/>.
    /// Only the verifier reads it: the other passes ignore it, because it is erased.
    /// </summary>
    internal abstract class ContractContent
    {
        /// <summary>The nodes directly under this one, in source order.</summary>
        internal abstract ImmutableArray<BoundNode> GetChildren();

        protected static ImmutableArray<BoundNode> NodesOf(params BoundNode?[] nodes) => [.. nodes.OfType<BoundNode>()];
    }

    /// <summary>A variable of a quantifier, over a half-open range, over the elements of a collection, or over its whole type.</summary>
    internal sealed class BoundQuantifierVariable(LocalSymbol symbol, BoundExpression? start, BoundExpression? end, BoundExpression? collection)
    {
        public LocalSymbol Symbol { get; } = symbol;
        public BoundExpression? Start { get; } = start;
        public BoundExpression? End { get; } = end;
        public BoundExpression? Collection { get; } = collection;

        public bool IsRange => End is object;
        public bool IsUnbounded => End is null && Collection is null;
    }

    /// <summary><c>forall</c>, <c>exists</c>, <c>sum</c>, <c>count</c>, <c>min</c> or <c>max</c>.</summary>
    internal sealed class QuantifierContent(
        SyntaxKind kind,
        ImmutableArray<BoundQuantifierVariable> variables,
        ImmutableArray<ImmutableArray<BoundExpression>> triggers,
        BoundExpression body) : ContractContent
    {
        /// <summary>The kind of the <see cref="Syntax.QuantifierExpressionSyntax"/>.</summary>
        public SyntaxKind Kind { get; } = kind;
        public ImmutableArray<BoundQuantifierVariable> Variables { get; } = variables;
        public ImmutableArray<ImmutableArray<BoundExpression>> Triggers { get; } = triggers;
        public BoundExpression Body { get; } = body;

        internal override ImmutableArray<BoundNode> GetChildren()
            => [.. Variables.SelectMany(v => NodesOf(v.Start, v.End, v.Collection)), .. Triggers.SelectMany(t => t), Body];
    }

    /// <summary><c>old(e)</c> or <c>old@label(e)</c>.</summary>
    internal sealed class OldContent(LabelSymbol? label, BoundExpression expression) : ContractContent
    {
        public LabelSymbol? Label { get; } = label;
        public BoundExpression Expression { get; } = expression;

        internal override ImmutableArray<BoundNode> GetChildren() => [Expression];
    }

    /// <summary><c>x in S</c>.</summary>
    internal sealed class MembershipContent(BoundExpression element, BoundExpression collection) : ContractContent
    {
        public BoundExpression Element { get; } = element;
        public BoundExpression Collection { get; } = collection;

        internal override ImmutableArray<BoundNode> GetChildren() => [Element, Collection];
    }

    /// <summary>
    /// <c>x == y</c> or <c>x != y</c> for two values of a type parameter, for which C# has no equality operator.
    /// </summary>
    internal sealed class EqualityContent(BoundExpression left, BoundExpression right, bool isNegated) : ContractContent
    {
        public BoundExpression Left { get; } = left;
        public BoundExpression Right { get; } = right;
        public bool IsNegated { get; } = isNegated;

        internal override ImmutableArray<BoundNode> GetChildren() => [Left, Right];
    }

    /// <summary><c>a[i..j]</c>, the elements of an array or of a sequence, as a sequence.</summary>
    internal sealed class SliceContent(BoundExpression receiver, BoundExpression? start, BoundExpression? end) : ContractContent
    {
        public BoundExpression Receiver { get; } = receiver;
        public BoundExpression? Start { get; } = start;
        public BoundExpression? End { get; } = end;

        internal override ImmutableArray<BoundNode> GetChildren() => NodesOf(Receiver, Start, End);
    }

    /// <summary><c>m with { [k] = v }</c>.</summary>
    internal sealed class MapUpdateContent(BoundExpression map, ImmutableArray<(BoundExpression Key, BoundExpression Value)> entries) : ContractContent
    {
        public BoundExpression Map { get; } = map;
        public ImmutableArray<(BoundExpression Key, BoundExpression Value)> Entries { get; } = entries;

        internal override ImmutableArray<BoundNode> GetChildren() => [Map, .. Entries.SelectMany(e => NodesOf(e.Key, e.Value))];
    }

    /// <summary>A statement that the compiled code does not contain: declaration of a ghost variable, assignment to ghost state, call to a ghost method.</summary>
    internal sealed class GhostStatementContent(BoundStatement statement) : ContractContent
    {
        public BoundStatement Statement { get; } = statement;

        internal override ImmutableArray<BoundNode> GetChildren() => [Statement];
    }

    /// <summary><c>assert P;</c> or <c>assert P by { … }</c>.</summary>
    internal sealed class AssertContent(BoundExpression condition, BoundStatement? proof) : ContractContent
    {
        public BoundExpression Condition { get; } = condition;
        public BoundStatement? Proof { get; } = proof;

        internal override ImmutableArray<BoundNode> GetChildren() => NodesOf(Condition, Proof);
    }

    /// <summary><c>assume P;</c></summary>
    internal sealed class AssumeContent(BoundExpression condition) : ContractContent
    {
        public BoundExpression Condition { get; } = condition;

        internal override ImmutableArray<BoundNode> GetChildren() => [Condition];
    }

    /// <summary><c>reveal F;</c></summary>
    internal sealed class RevealContent(MethodSymbol function) : ContractContent
    {
        public MethodSymbol Function { get; } = function;

        internal override ImmutableArray<BoundNode> GetChildren() => [];
    }

    internal sealed class BoundCalcStep(SyntaxKind operatorKind, BoundStatement? hint, BoundExpression expression)
    {
        /// <summary>The kind of the token between the previous expression and this one.</summary>
        public SyntaxKind OperatorKind { get; } = operatorKind;
        public BoundStatement? Hint { get; } = hint;
        public BoundExpression Expression { get; } = expression;
    }

    /// <summary><c>calc { e0; == e1; … }</c></summary>
    internal sealed class CalcContent(BoundExpression first, ImmutableArray<BoundCalcStep> steps) : ContractContent
    {
        public BoundExpression First { get; } = first;
        public ImmutableArray<BoundCalcStep> Steps { get; } = steps;

        internal override ImmutableArray<BoundNode> GetChildren() => [First, .. Steps.SelectMany(s => NodesOf(s.Hint, s.Expression))];
    }

    /// <summary><c>forall k in 0..n ensures P { … }</c>, as a statement.</summary>
    internal sealed class ForAllStatementContent(
        ImmutableArray<BoundQuantifierVariable> variables,
        ImmutableArray<BoundExpression> requires,
        ImmutableArray<BoundExpression> ensures,
        BoundStatement body) : ContractContent
    {
        public ImmutableArray<BoundQuantifierVariable> Variables { get; } = variables;
        public ImmutableArray<BoundExpression> Requires { get; } = requires;
        public ImmutableArray<BoundExpression> Ensures { get; } = ensures;
        public BoundStatement Body { get; } = body;

        internal override ImmutableArray<BoundNode> GetChildren()
            => [.. Variables.SelectMany(v => NodesOf(v.Start, v.End, v.Collection)), .. Requires, .. Ensures, Body];
    }

    /// <summary>The clauses of a loop. They are the first statement of its body.</summary>
    internal sealed class LoopContractContent(
        ImmutableArray<BoundExpression> invariants,
        ImmutableArray<BoundExpression> modifies,
        ImmutableArray<BoundExpression> decreases,
        Location? decreasesStar,
        LocalSymbol? ghostIndex) : ContractContent
    {
        public ImmutableArray<BoundExpression> Invariants { get; } = invariants;

        /// <summary>The frame of the loop, or default to use the one of the method.</summary>
        public ImmutableArray<BoundExpression> Modifies { get; } = modifies;

        /// <summary>The termination measure, empty when it must be inferred.</summary>
        public ImmutableArray<BoundExpression> Decreases { get; } = decreases;

        /// <summary>The position of <c>decreases *</c>, or null.</summary>
        public Location? DecreasesStar { get; } = decreasesStar;
        public LocalSymbol? GhostIndex { get; } = ghostIndex;

        internal override ImmutableArray<BoundNode> GetChildren() => [.. Invariants, .. Modifies.NullToEmpty(), .. Decreases];
    }
}
