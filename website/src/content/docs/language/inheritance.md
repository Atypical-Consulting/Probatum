---
title: Inheritance and interfaces
description: Contracts on interface members and overrides, and how the Liskov substitution principle constrains them.
sidebar:
  order: 12
---

Contracts follow the Liskov substitution principle: a derived object must be able to replace the base object without surprising the caller.

| Clause | In an override or an implementation | Diagnostic |
| --- | --- | --- |
| `requires` | can be **weakened**: it must be implied by the one of the base | `FV0005` `OverridePreconditionTooStrong` |
| `ensures` | **inherited** and combined with "and"; you can add more | `FV0004` `InheritedPostconditionMightNotHold` |
| `modifies`, `reads` | cannot grow | `FV0016` `ModifiesViolation`, `FV0017` `ReadsViolation` |
| `throws` | cannot declare a new exception | `FV0037` `UndeclaredException` |

## Interfaces

Interface members carry contracts, ended by `;`:

```csharp
public interface IShape
{
    pure integer Area()
        ensures result >= 0;
}
```

An implementation inherits the contract without repeating it, and must respect it:

```csharp
public sealed class Square : IShape
{
    public readonly int Side;

    public Square(int side)
        ensures Side == side
    {
        Side = side;
    }

    public pure integer Area() => (integer)Side * Side;
}

public sealed class BrokenShape : IShape
{
    public pure integer Area() => -1;   // error FV0004: A postcondition inherited from 'IShape.Area()' might not hold
}
```

A virtual call, or a call through an interface, is verified against the contract declared in the static type of the call. This is what makes virtual calls provable without knowing the concrete class:

```csharp
public static void Use(IShape s)
{
    assert s.Area() >= 0;
}
```

The same holds for a `static` method that implements a `static abstract` member, called as `T.M()` through a type parameter constrained by the interface.

A member inherited from a base class that does not implement the interface is only verified against its own contract. When it implements an interface member that has a contract (every member of verified code has one, even without clauses), the derived class is refused:

```csharp
public class Base
{
    public pure integer Area() => -1;
}

public sealed class Derived : Base, IShape   // error FV0049: not supported in verified code
{
}
```

Declare the member again in `Derived`, or let `Base` implement `IShape`, with the same nullable annotations.

## Overrides

```csharp
public class Base
{
    public virtual int F(int x)
        requires x > 0
        ensures result > 0
        => x;
}

// OK: weaker precondition, stronger postcondition
public class Weaker : Base
{
    public override int F(int x)
        requires x > -10
        ensures x > 0 ==> result == x
        => x > 0 ? x : 1;
}

public class Stronger : Base
{
    public override int F(int x)
        requires x > 10   // error FV0005 (possible counterexample: x = 1)
        => x;
}

public class Looser : Base
{
    public override int F(int x) => 0;   // error FV0004: violates the inherited ensures result > 0
}
```

Only the contract of `Base` matters to a caller that holds a `Base`:

```csharp
public static int Call(Base b)
    ensures result > 0
    => b.F(5);
```

The `otherwise` guards are not inherited: an override does not run the guards of its base.

## Generics

Generics are supported: a type parameter is opaque, and its interface constraints bring the contracts of the interface.

## Known limit

A class with an invariant that implements an interface gets `FV0005` if the interface does not require the invariant. See [Known limits](/Probatum/reference/limits/).
