---
title: Method contracts
description: Preconditions with requires, postconditions with ensures and result, run-time guards with otherwise, earlier states with old and old@label, and the visibility of contracts.
sidebar:
  order: 2
---

A method contract says what a method needs from its caller and what it guarantees in return. The verifier proves the method against its contract, and proves each call against the contract of the method called.

## requires

A precondition is an obligation of the **caller**. In the body, it is assumed to be true; at each call site, it must be proved. A method can have several `requires` clauses: they are combined with "and".

## ensures and result

A postcondition is an obligation of the **method**: it must be true at every `return`. In an `ensures`, the keyword `result` denotes the returned value.

```csharp
public static int Abs(int x)
    requires x != int.MinValue
    ensures result >= 0
    ensures result == x || result == -x
{
    return x < 0 ? -x : x;
}
```

A caller proves the precondition and then uses the postcondition, without looking at the body:

```csharp
public static int UseAbs(int y)
    requires y > -100
    ensures result >= 0
{
    return Abs(y);
}
```

Without `requires y > -100`, the call fails, because `y` could be `int.MinValue`:

```csharp
public static int UseAbsBad(int y)
{
    return Abs(y);   // error FV0001 (possible counterexample: y = -2147483648)
}
```

A postcondition that the body does not establish is reported on the clause:

```csharp
public static int Sign(int x)
    ensures result == 1 || result == -1   // error FV0002 (possible counterexample: x = 0)
{
    return x > 0 ? 1 : (x < 0 ? -1 : 0);
}
```

Rules:

- `result` in a `void` method is an error (`FV0044`, `ResultInVoidMethod`).
- A parameter named `result` makes the clause ambiguous, and is an error (`FV0045`, `ResultIsAmbiguous`).

### Expression bodies

After the clauses, `=>` opens the expression body. In a clause, `identifier =>` is never a lambda (see [Syntax and principles](/Probatum/language/syntax/#resolved-ambiguities)).

```csharp
public static int Max(int a, int b)
    ensures result >= a && result >= b
    ensures result == a || result == b
    => a >= b ? a : b;
```

## otherwise

`requires P otherwise E` does two things: the precondition must still be proved by verified callers, and the compiler also generates a run-time guard that throws `E` when `P` is false. This is useful for public APIs that code without contracts calls.

```csharp
public static int Divide(int a, int b)
    requires b != 0 otherwise DivideByZeroException
    requires !(a == int.MinValue && b == -1) otherwise OverflowException
    ensures result == a / b
{
    return a / b;
}
```

`otherwise` must be followed by an exception type. Anything else is the syntax error `CS9900` (`ContractSyntaxError`), "Malformed contract: 'otherwise' must be followed by an exception type.":

```csharp
public static void BadOtherwise(int x)
    requires x > 0 otherwise 42   // error CS9900
{ }
```

`otherwise` never exempts verified code from proving the precondition.

The guard is compiled code, run before the body of the member (after the call to `base(...)` or `this(...)` in a constructor):

- its condition cannot use ghost state (`FV0022`, `GhostInCompiledCode`), its arithmetic is the arithmetic of the machine (`FV0028`, `OverflowPossible`), and it declares no variable;
- the exception is a non-abstract type with an accessible constructor without parameters;
- only the clauses of the member itself generate a guard: a member of an interface or an abstract member has no body, and an override does not run the guards of its base.

An exception named by `otherwise` counts as declared by the method: see [Exceptions](/Probatum/language/exceptions-and-nullability/#exceptions).

## old

`old(e)` evaluates `e` in the state of the heap on entry to the method. It is only valid in a context with two states: `ensures`, the body of the method, loop invariants. In a `requires`, it is an error (`FV0042`, `OldNotAllowedHere`).

```csharp
public class Counter
{
    public int Value;

    public void Increment()
        requires Value < int.MaxValue
        modifies this
        ensures Value == old(Value) + 1
    {
        Value++;
    }
}
```

On an array, `old(a[i])` denotes the content of the element on entry, not the reference:

```csharp
public static void Swap(int[] a, int i, int j)
    requires 0 <= i && i < a.Length && 0 <= j && j < a.Length
    modifies a
    ensures a[i] == old(a[j]) && a[j] == old(a[i])
    ensures forall k in 0..a.Length => k != i && k != j ==> a[k] == old(a[k])
{
    (a[i], a[j]) = (a[j], a[i]);
}
```

### old@label

`old@L(e)` evaluates `e` in the state of the program at the C# label `L:`. An unknown label is an error (`FV0043`, `UnknownLabel`).

```csharp
public void AddThree()
    requires Value < 100
    modifies this
    ensures Value == old(Value) + 3
{
    Value++;
mid:
    Value += 2;
    assert Value == old@mid(Value) + 2;
}
```

## Visibility of contracts

A caller must be able to read and establish the contract imposed on it. A `requires` or an `ensures` can therefore only mention members that are **at least as visible** as the method (`FV0039`, `ContractVisibilityViolation`). To expose internal state, declare a public `pure` property or a public `ghost` member. The body of a predicate (such as `Valid()`) can read private fields, and so can class invariants.

```csharp
public class Wallet
{
    private int balance;

    public pure int Balance => balance;

    // OK: the contract goes through a public pure property
    public void Deposit(int amount)
        requires amount > 0 && Balance <= int.MaxValue - amount
        modifies this
        ensures Balance == old(Balance) + amount
    {
        balance += amount;
    }

    // OK: a private method may mention a private field
    private void Reset()
        modifies this
        ensures balance == 0
    {
        balance = 0;
    }
}
```

A public method cannot mention the private field:

```csharp
public void Withdraw(int amount)
    requires amount > 0
    requires amount <= balance   // error FV0039
    modifies this
{
    balance -= amount;
}
```

```
error FV0039: 'Wallet.balance' is less visible than 'Wallet.Withdraw(int)', whose contract mentions it
```

The same applies to an `internal` member in the contract of a `public` method.

## Related pages

- [Frames: modifies and reads](/Probatum/language/frames/) explains `modifies this`.
- [Exceptions and nullability](/Probatum/language/exceptions-and-nullability/) covers `throws`.
- [Inheritance](/Probatum/language/inheritance/) covers contracts on overrides and interfaces.
