// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;

namespace Verifier.Ivl;

/// <summary>A function of the logic that the program declares.</summary>
public sealed record Function(string Name, ImmutableArray<Sort> Parameters, Sort Result);

/// <summary>A constructor of a <see cref="Datatype"/>. The fields are functions that select the components.</summary>
public sealed record Constructor(string Name, ImmutableArray<Variable> Fields);

/// <summary>A sort whose values are built by its constructors.</summary>
public sealed record Datatype(Sort Sort, ImmutableArray<Constructor> Constructors);

/// <summary>What the solver must know and prove for one member of the source.</summary>
public sealed class IvlProgram
{
    public required string Name { get; init; }
    public List<Datatype> Datatypes { get; } = [];
    public List<Function> Functions { get; } = [];
    public List<Expr> Axioms { get; } = [];
    public List<Procedure> Procedures { get; } = [];

    public override string ToString() => IvlPrinter.Print(this);
}

/// <summary>A control flow graph. Its first block is the entry.</summary>
public sealed class Procedure(string name)
{
    public string Name { get; } = name;
    public List<Block> Blocks { get; } = [];
}

public sealed class Block(string label)
{
    public string Label { get; } = label;
    public List<Statement> Statements { get; } = [];
    public List<Block> Successors { get; } = [];

    /// <summary>The invariants, when the block is the head of a loop, or null.</summary>
    public List<Invariant>? Invariants { get; set; }

    public override string ToString() => Label;
}

public abstract record Statement;

public sealed record Assign(Variable Target, Expr Value) : Statement
{
    /// <summary>
    /// The start of the name of the variables that stand for a value of the source. The proofs that use such a value depend on its assignment.
    /// </summary>
    public const string SourcePrefix = ".source.";
}

public sealed record Havoc(Variable Target) : Statement;

public sealed record Assume(Expr Condition) : Statement
{
    /// <summary>The assertions that have proved the condition, for the invariant of a loop.</summary>
    public ImmutableArray<int> Obligations { get; init; } = [];
}

/// <summary>An obligation. Once it is checked, the code that follows can rely on it.</summary>
/// <param name="Id">What the translator uses to find the diagnostic and its position.</param>
/// <param name="Values">The terms whose value explains a failure, with the name of the source variable.</param>
public sealed record Assert(Expr Condition, int Id, ImmutableArray<(string Name, Expr Value)> Values) : Statement
{
    /// <summary>False for a condition that would not help the code that follows, like a quantifier without trigger.</summary>
    public bool IsAssumed { get; init; } = true;
}

/// <summary>A condition that holds each time the head of a loop is reached.</summary>
/// <param name="Entry">The obligation when the loop is entered, or null for a condition that holds by construction.</param>
/// <param name="Maintained">The obligation at the end of an iteration, or null for a condition that holds by construction.</param>
public sealed record Invariant(Expr Condition, int? Entry, int? Maintained, ImmutableArray<(string Name, Expr Value)> Values);
