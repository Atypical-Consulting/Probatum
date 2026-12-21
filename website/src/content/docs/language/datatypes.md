---
title: Datatypes
description: Algebraic datatypes as closed hierarchies of records, exhaustive matching, structural termination, and equality.
sidebar:
  order: 10
---

The algebraic datatypes of Dafny are written with C# records and the `closed` modifier of C# 15.

```csharp
public closed record Tree
{
    public sealed record Leaf : Tree;
    public sealed record Node(Tree Left, int Value, Tree Right) : Tree;
}
```

:::note
`closed` is a C# 15 feature. On a `net10.0` project, set `<LangVersion>preview</LangVersion>` (or `15`) to use it.
:::

A `closed` type is implicitly abstract: `abstract` is not written. C# 15 reserves the subclasses to the assembly of the type; a project with contracts is stricter: no subclass can be declared outside of the type itself (`FV0036`, `ClosedTypeExtended`).

```csharp
public sealed record Extra : Tree;   // error FV0036
```

## What closed gives the verifier

### Exhaustiveness is proved

A `switch` without `default` must cover every case (`FV0035`, `MatchNotExhaustive`). A precondition such as `requires t is Tree.Node` can make a partial match exhaustive.

```csharp
public static pure integer Size(Tree t)
    ensures result >= 0
    => t switch
    {
        Tree.Leaf => 0,
        Tree.Node(var l, _, var r) => Size(l) + 1 + Size(r),
    };

public static pure int Root(Tree t)
    => t switch                       // error FV0035: The switch might not cover every case
    {
        Tree.Node(_, var v, _) => v,
    };

public static pure int RootOk(Tree t)
    requires t is Tree.Node
    => t switch
    {
        Tree.Node(_, var v, _) => v,
    };
```

The standard C# compiler does not read the precondition: on `RootOk`, it still reports its usual warning `CS8509` (the switch expression is not exhaustive). The proof is what counts.

### Structural termination

Positional records are immutable, so they are built from the bottom up and are acyclic. A recursive call on a subterm (`Size(l)`) terminates without `decreases`. A call on a rebuilt term is not structural (`FV0014`, `TerminationMightFail`).

```csharp
public static pure bool AllPositive(Tree t)
    => t switch
    {
        Tree.Leaf => true,
        Tree.Node(var l, var v, var r) => v > 0 && AllPositive(l) && AllPositive(r),
    };

public static pure int Weird(Tree t)
    => t switch
    {
        Tree.Leaf => 0,
        Tree.Node n => Weird(new Tree.Node(n.Left, n.Value, n.Right)),   // error FV0014
    };
```

### No reads clause

A pure function over an immutable record reads no mutable state, so it needs no `reads` clause.

## Equality

The equality `==` of a datatype is mathematical equality in a contract. In compiled code, it is accepted only if the program computes the same equality: a component whose class can redefine `Equals` (a class that is not sealed, an interface, a type parameter) is refused (`FV0049`, `NotSupportedInVerifiedCode`). A record that declares its own `Equals` is not a datatype.

## Known limits

A generic datatype that contains ever larger instances of itself is not supported in v1 (`FV0049`). See [Known limits](/Probatum/reference/limits/).
