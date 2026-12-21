---
title: Libraries and assemblies
description: The scope of verification, [NotVerified], calls to code without contracts, contracts for blocks, the prelude, contracts across assemblies, and lambdas.
sidebar:
  order: 13
---

A verified project calls code it did not write: the .NET base class library, NuGet packages, other projects. This page explains how the verifier handles each of them.

## The scope of verification

Verification is enabled per project with the MSBuild property `<VerifyContracts>true</VerifyContracts>`. A type or a member can leave it with `[NotVerified]`, which allows a progressive adoption in existing code. The contract of a `[NotVerified]` member, if it has one, is assumed by its callers.

```csharp
[NotVerified]
public static int Native(int x)
    ensures result >= 0
    => x < 0 ? 0 : x;

public static int UsesNative(int x)
    ensures result >= 0
    => Native(x);   // relies on the contract of Native, which is not proved
```

## Calls outside of the scope

In verified code, calling a member **without a contract** (unverified code, a NuGet package, the BCL) is an error (`FV0038`, `MissingContract`). The fix is a `contracts for` block. The verifier never assumes an implicit contract: this is the guarantee that a proof relies on nothing hidden.

```csharp
public static void Log()
{
    Console.WriteLine("hello");   // error FV0038: 'System.Console.WriteLine(string?)' has no contract
}

[NotVerified]
public static void Trace(string msg) => Console.WriteLine(msg);

public static void UsesTrace()
{
    Trace("x");                   // error FV0038: a [NotVerified] member without a contract
}
```

In the other direction, unverified code can call verified code; only the `otherwise` guards protect it at run time. The public APIs of a verified library should therefore use `otherwise` on their preconditions.

## The prelude

The verifier ships a minimal **prelude** of contracts, always loaded:

- the constructor, `ReferenceEquals`, `Equals`, `GetHashCode` and `ToString` of `object`;
- `string.Length`, the indexer of `string` and `string.IsNullOrEmpty`;
- arrays and `Arrays.Create`;
- the constructors of the common exceptions: `Exception`, `ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `ArithmeticException`, `DivideByZeroException`, `FormatException`, `IndexOutOfRangeException`, `InvalidCastException`, `InvalidOperationException`, `KeyNotFoundException`, `NotImplementedException`, `NotSupportedException`, `NullReferenceException`, `OverflowException`, `TimeoutException`;
- the usual members of [`Math` and `MathF`](#math).

Everything else in the BCL (collections, LINQ...) comes from separate packages of contracts, versioned with the BCL they describe, or from your own `contracts for` blocks.

```csharp
public static void Prelude(string s)
    requires s.Length > 0
    throws ArgumentException
{
    if (s[0] == ' ') throw new ArgumentException();
}
```

### Math

These members are `pure`, so that contracts can use them too:

- `Abs`, `Min`, `Max` and `Sign` for every numeric type, and `Clamp` for the integers and `decimal`, have an exact contract. `Math.Abs(int.MinValue)`, a `Clamp` whose limits are in the wrong order and `Math.Sign(double.NaN)` are errors (`FV0001`). `Min` and `Max` give NaN as soon as an argument is NaN.
- `Floor`, `Ceiling`, `Truncate` and `Round` of `decimal`, `double` and `float` say on which side of the argument the result is, and how far (less than 1, at most 0.5 for `Round`). For `decimal`, `result % 1 == 0`. `Math.Round(d, n)` is at most 0.005 away from `d` when `n >= 2`. A `MidpointRounding` must be `ToEven` or `AwayFromZero`.
- `Sqrt` of `double` and `float` gives NaN for a negative number. Otherwise, the result is not negative, and it lies between 1 and the argument.

```csharp
public static decimal Price(decimal net, decimal rate)
    requires 0 <= net && net <= 1000000 && 0 <= rate && rate <= 1
    ensures 0 <= result && result <= 2000001
    => Math.Round(net * (1 + rate), 2, MidpointRounding.AwayFromZero);

public static long AbsAny(long x) => Math.Abs(x);   // error FV0001: x can be long.MinValue
```

A `contracts for` block of your project, or of a package, replaces the contract of the prelude for the members that it describes.

## contracts for

The code of the BCL and of NuGet packages has no contracts. A `contracts for` block adds them without touching that code. Without it, every call to a library would be a black box that a proof could not use.

```csharp
contracts for System.Math
{
    public static int Abs(int value)
        requires value != int.MinValue otherwise OverflowException
        ensures result >= 0
        ensures result == value || result == -value;
}

contracts for System.Collections.Generic.List<T>
{
    public ghost seq<T> Model { get; }

    public List()
        ensures Model == [];

    public int Count { get ensures result == Model.Length; }

    public T this[int index]
    {
        get
            requires 0 <= index && index < Count otherwise ArgumentOutOfRangeException
            ensures result == Model[index];
    }

    public void Add(T item)
        modifies this
        ensures Model == old(Model) + [item];
}
```

With these blocks, verified code can use `Math.Abs` and `List<T>`:

```csharp
public static int Distance(int a, int b)
    requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
    ensures result >= 0
    => Math.Abs(a - b);

public static int AbsAny(int x) => Math.Abs(x);   // error FV0001 (possible counterexample: x = -2147483648)

public static void Lists()
{
    var l = new List<int>();
    l.Add(42);
    assert l.Count == 1;
    assert l[0] == 42;
}
```

The rules:

- Each declared member must exist in the target type with the same signature (`FV0040`, `ContractTargetNotFound`).
- The contracts are **assumed**: they are not proved against the code of the library. A wrong contract is therefore a source of inconsistency, like an `assume`.
- A block can add ghost members (`Model`) that do not exist in the real type.
- The contracts of accessors go after `get` or `set`.
- A `get` accessor is implicitly `pure`, unless it declares a `modifies`. Methods must be written `pure` to be usable in a contract.
- The type arguments of the block (`List<T>`) are the names that the block gives to the type parameters of the target. The parameters of methods can also be renamed.
- A member can only have one out-of-band contract: two contracts assumed together could contradict each other (`CS9900`, `ContractSyntaxError`). A contract of the prelude is replaced instead.
- These blocks are meant to be distributed in packages of contracts (for example a package of contracts for the BCL).

A ghost `Model` of type `seq` is also what makes [`foreach`](/Probatum/language/loops-and-termination/#foreach) work on a collection.

```csharp
contracts for System.Math
{
    public static int Abss(int value)   // error FV0040: 'Abss' does not exist in 'System.Math'
        ensures result >= 0;
}
```

## Contracts across assemblies

The contracts of a project travel with its assembly, in an attribute: a project that references it reads them without the sources. It sees what a caller is allowed to see:

- the contracts of the members, the subset types, the ghost members, the datatypes and the `contracts for` blocks;
- the body of a `pure` function and the condition of an `invariant` stay hidden: the caller knows that the invariant exists and holds, without knowing what it says. A public `pure` function that is useful to clients therefore declares an `ensures`;
- a contract that mentions an element the client cannot see makes the member unusable (`FV0049`, `NotSupportedInVerifiedCode`), never silently weaker;
- termination is proved across assemblies: an imported member that can call an overridable member is assumed to be able to call back the overrides of the client.

For example, in a library:

```csharp
public static class Geometry
{
    public static pure int Twice(int x)
        requires -1000 <= x && x <= 1000
        ensures result == 2 * x
        => x + x;

    public static pure int Hidden(int x)
        requires -1000 <= x && x <= 1000
        => x + 1;
}
```

In a project that references it, `assert Geometry.Twice(3) == 6;` is proved through the `ensures`, but `assert Geometry.Hidden(3) == 4;` fails with `FV0006`: the body of `Hidden` is not exported.

Not carried in v1: generic or virtual ghost methods, operators, events and explicit interface implementations.

## Lambdas and delegates

A lambda is only accepted in verified code as the argument of a parameter declared `pure Func<...>`. It is then verified pure and total (`FV0020`, `LambdaNotPure` otherwise), and the verifier can reason about its calls. Delegates without a contract fall under `MissingContract`.

```csharp
public static int Apply(Func<int, int> f) => f(1);            // error FV0038: 'System.Func<int, int>.Invoke(int)' has no contract

public static int ApplyPure(pure Func<int, int> f) => f(1);   // OK: a pure Func is pure and total by construction

public static int UseApply()
    => ApplyPure((x) => x / 2);
```

A lambda that can fail is refused, with the reason:

```csharp
public static string[] CreateBad(int n, string?[] src)
    requires n >= 0
    => Arrays.Create(n, i => src[i]!);   // error FV0020: This lambda might not be pure and total: The index might be out of range
```

## Constructs outside of v1

Some constructs are refused in verified code with `FV0049` (`NotSupportedInVerifiedCode`): iterators with `yield`, `Span<T>`, `lock`, `dynamic` and others. Put them in `[NotVerified]` members. The full list is in [Known limits](/Probatum/reference/limits/).
