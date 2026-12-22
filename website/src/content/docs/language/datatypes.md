---
title: Datatypes
description: Algebraic datatypes as closed hierarchies of records and C# 15 unions, exhaustive matching, structural termination, and equality.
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

## Unions

A `union` declaration of C# 15 groups types that already exist. In verified code, a union is a datatype too: its value is one of the cases, with a content of that type.

```csharp
public sealed record NotReady(int MissingDays);
public sealed record Reading(decimal Value);
public union Rsi(NotReady, Reading);

public static Rsi At(int days)
    requires 0 <= days
    ensures days >= 15 ==> result is Reading
    => days < 15 ? new NotReady(15 - days) : new Reading(50m);
```

- The conversion of a value of a case gives that case, with the value as its content. `new Rsi(x)` means the same.
- `u is Reading` tests the case, and `u is Reading x` gives the content to `x`. The other patterns (constant, relational, the properties of a case) look at the content, as in C#.
- A `switch` without `default` must cover every case (`FV0035`), and a precondition such as `requires u is Reading` can make a partial match exhaustive.

### Never empty

At run time, a union also has an empty value: the one of `default(Rsi)`, whose `Value` is `null`. A `switch` that covers every case then throws `SwitchExpressionException`. The type `Rsi` excludes that value, as `string` excludes `null`: a parameter, a result, a field or an array element of type `Rsi` is never empty, and the code that creates a union proves it, with the diagnostics of `null`.

| Creation of the empty value | Diagnostic |
| --- | --- |
| `default(Rsi)`, `default` converted to `Rsi` or to a tuple that contains a union, `new Rsi()` | `FV0049` |
| conversion of a case that can be `null` (a `Reading?`), then an assignment or a return | `FV0030` `NullForgivingUnproven` |
| the same conversion passed as an argument | `FV0001` `PreconditionMightNotHold` |
| `new Rsi[n]` with `n > 0` | `FV0032` `NonNullArrayNotInitialized` |
| a field of type `Rsi` without a value at the end of the constructor | `FV0031` `NonNullFieldNotInitialized` |

### Disjoint cases

A pattern tests the type of the content, not the case that built the union: with two cases that overlap, such as a class and its subclass, a value built from one is also matched by the other. So the cases must be disjoint: each one is a non-nullable value type, a sealed class or a `closed` datatype, and none converts implicitly to another.

These are refused (`FV0049`, `NotSupportedInVerifiedCode`): a union whose cases can overlap (an interface, a class that is not sealed, a type parameter, a conversion from one to another), a generic union or one whose body declares members, the members of a union (`Value`, `Equals`, `ToString`…: only its constructors, which create a case, make sense), a union pattern on a `Rsi?` value, and a type marked `[Union]` without a `union` declaration.

Unions work out of the box on `net11.0`. On `net10.0`, which has neither `UnionAttribute` nor `IUnion`, the project declares both itself, as C# expects for any compiler type that the framework lacks (otherwise `CS0518`). The package ships no copy of them. The constructor of `Attribute` has no contract, so mark the attribute `[NotVerified]`:

```csharp
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    [Probatum.Contracts.NotVerified]
    public sealed class UnionAttribute : Attribute;

    public interface IUnion
    {
        object? Value { get; }
    }
}
```

A union declared in another verified assembly is supported.

## Equality

The equality `==` of a datatype is mathematical equality in a contract. In compiled code, it is accepted only if the program computes the same equality: a component whose class can redefine `Equals` (a class that is not sealed, an interface, a type parameter) is refused (`FV0049`, `NotSupportedInVerifiedCode`). A record that declares its own `Equals` is not a datatype.

## Known limits

A generic datatype that contains ever larger instances of itself is not supported in v1 (`FV0049`). See [Known limits](/Probatum/reference/limits/).
