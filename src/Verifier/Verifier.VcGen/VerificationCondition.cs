// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Verifier.Ivl;

namespace Verifier.VcGen;

/// <summary>
/// The formulas to check for a procedure. An obligation holds when its assumptions and the negation of its goal have no
/// common model with the facts of the blocks.
/// </summary>
public sealed record VerificationCondition(ImmutableArray<Variable> Variables, ImmutableArray<VcBlock> Blocks);

/// <param name="Reached">Is true when the execution enters the block.</param>
/// <param name="Entry">What the execution has done before it enters the block.</param>
/// <param name="Facts">What the successors know when the execution has completed the block.</param>
/// <param name="Ancestors">The blocks that can come before this one, as indexes in <see cref="VerificationCondition.Blocks"/>.</param>
public sealed record VcBlock(Variable Reached, Expr Entry, ImmutableArray<Fact> Facts, ImmutableSortedSet<int> Ancestors, ImmutableArray<Obligation> Obligations);

/// <param name="Assumptions">
/// What the block knows before the assertion, including the previous assertions. It starts with the assumptions of the
/// previous obligation of the block.
/// </param>
public sealed record Obligation(int Id, ImmutableArray<Fact> Assumptions, Expr Goal, ImmutableArray<(string Name, Expr Value)> Values);

/// <summary>Something that the solver knows, and where it comes from.</summary>
public sealed record Fact(Expr Condition)
{
    /// <summary>The variable that stands for a value of the source (<see cref="Assign.SourcePrefix"/>), when the fact is its assignment.</summary>
    public string? Source { get; init; }

    /// <summary>The assertions that have proved the condition.</summary>
    public ImmutableArray<int> Obligations { get; init; } = [];
}
