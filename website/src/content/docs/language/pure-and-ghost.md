---
title: Pure functions and ghost code
description: Pure methods and properties, reads, opaque and reveal, unfolding with Fuel, and ghost variables, fields and methods.
sidebar:
  order: 6
---

Contracts can only call code without side effects, and proofs often need state that the program itself does not need. Pure functions and ghost code cover both.

## pure

The modifier `pure` declares a method or a property **without side effects**. It is the only kind of method that can be called in a contract (`FV0018`, `ImpureCallInContract` otherwise). A pure method must:

- write nothing to the heap (`FV0019`, `WriteInPureMethod`);
- be **total**: terminate and never throw an exception, which means proving its indexes, divisions and dereferences;
- declare what it reads with `reads` (`FV0017`, `ReadsViolation` otherwise). An instance pure member reads `this` implicitly.

```csharp
public static pure int Square(int x)
    requires -46340 <= x && x <= 46340
    => x * x;

public static int SquarePlusOne(int x)
    requires -1000 <= x && x <= 1000
    ensures result == Square(x) + 1
    => x * x + 1;
```

A pure property, used by contracts of the class and of its clients:

```csharp
public pure int Count => count;
```

The errors a pure method can produce:

```csharp
public static pure int SneakyWrite(int[] a)
    requires a.Length > 0
    reads a
{
    a[0] = 0;   // error FV0019: A pure method cannot write to the heap
    return a[0];
}

public static pure int Head(int[] a)
    reads a
    => a[0];    // error FV0024: The index might be out of range (a pure function is total)

public static pure int HeadNoReads(int[] a)
    requires a.Length > 0
    => a[0];    // error FV0017: This read might be outside of the 'reads' clause
```

## How the verifier sees a pure function

A pure function is known to the verifier by its contract **and** by its body, unfolded up to 2 levels (the "fuel" is 2). This is why `SquarePlusOne` above proves `result == Square(x) + 1` without an `ensures` on `Square`.

The attribute `[Fuel(n)]` changes the number of levels for one function:

```csharp
[Fuel(4)]
public static pure integer Sum(integer n)
    requires n >= 0
    decreases n
    => n == 0 ? 0 : n + Sum(n - 1);

public static void Three()
{
    assert Sum(3) == 6;   // needs more than 2 unfoldings
}
```

With the default fuel of 2, the same assertion fails. For a fact such as `Sum(100) == 5050`, prove a [lemma](/Probatum/language/proofs/#lemma) instead.

### opaque and reveal

An `opaque pure` function is known only by its contract (fuel 0). Its body is visible only after `reveal F;`, in the current scope. It keeps proofs fast and stable when a definition is large.

```csharp
public static opaque pure int Secret(int x)
    requires 0 <= x && x <= 1000
    => x + 1;

public static void UseSecret()
{
    reveal Secret;
    assert Secret(1) == 2;
}
```

Without `reveal Secret;`, the same `assert` fails with `FV0006`: only the contract is known, and it says nothing about the value.

## ghost

`ghost` applies to local variables, fields and methods. Ghost code serves the proof and disappears from the compiled program. A ghost value can never influence a compiled value (`FV0022`, `GhostInCompiledCode`). A `pure` function whose body reads ghost state is itself ghost, without having to say so.

```csharp
public static int CountSteps(int n)
    requires 0 <= n && n <= 1000
    ensures result == n
{
    int i = 0;
    ghost integer steps = 0;
    while (i < n)
        invariant 0 <= i && i <= n
        invariant steps == i
    {
        i++;
        steps = steps + 1;
    }
    assert steps == n;
    return i;
}
```

A ghost value cannot flow into compiled code:

```csharp
public static int Leak(int n)
{
    ghost int g = n;
    return g;   // error FV0022: 'g' is ghost and cannot be used in compiled code
}
```

A ghost field records state that only the specification needs. A public ghost member is also the way to expose internal state to contracts (see [visibility](/Probatum/language/method-contracts/#visibility-of-contracts)):

```csharp
public class Tracked
{
    public int Value;
    public ghost integer Writes;

    public void Set(int v)
        modifies this
        ensures Value == v
        ensures Writes == old(Writes) + 1
    {
        Value = v;
        Writes = Writes + 1;
    }
}
```

Arithmetic in ghost code is mathematical: a `ghost int` is not bounded. Ghost code cannot write to the compiled state of the heap (`FV0021`, `WriteInGhostContext`).

The [mathematical types](/Probatum/language/specification-types/#mathematical-types) (`integer`, `seq`, `set`, `multiset`, `map`) are the usual types of ghost state.

## Related pages

- [Proof statements and lemmas](/Probatum/language/proofs/) covers `assert`, `assume`, lemmas and `calc`.
- [Frames](/Probatum/language/frames/) covers `reads` in detail.
