---
title: Exceptions and nullability
description: Declared exceptions with otherwise and throws, exceptional postconditions, programming errors, and nullable reference types turned into proved guarantees.
sidebar:
  order: 11
---

## Exceptions

A method can only throw the exceptions it **declares**. Two clauses declare an exception:

- `requires P otherwise E`: `E` is thrown by the generated guard (see [otherwise](/Probatum/language/method-contracts/#otherwise));
- `throws E ensures Q`: the method may throw `E`, and when it does, `Q` is true.

```csharp
public class Account
{
    public int Balance;

    public void Withdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures Balance == old(Balance) - amount
        throws InvalidOperationException ensures Balance == old(Balance)
    {
        if (amount > Balance) throw new InvalidOperationException();
        Balance -= amount;
    }
}
```

- `ensures` without `throws` applies only to the normal return.
- `throws E ensures Q` applies to `E` and its subclasses. `throws E` alone is allowed (no guarantee about the state).
- A public instance method must restore the class invariant before it throws (`FV0011`, `InvariantMightNotHoldOnExit`). As in an `ensures`, `Q` can therefore rely on it and call the public `pure` members of `this`.
- Throwing or letting propagate an undeclared exception is an error (`FV0037`, `UndeclaredException`), including when it comes from a call.
- A false exceptional postcondition produces `FV0003` (`ExceptionalPostconditionMightNotHold`).
- In a `try`/`catch`, the block `catch (E)` can assume the exceptional postcondition of the call that threw it.

```csharp
public static bool TryWithdraw(Account a, int amount)
    requires amount > 0
    modifies a
    ensures result ==> a.Balance == old(a.Balance) - amount
    ensures !result ==> a.Balance == old(a.Balance)
{
    try { a.Withdraw(amount); return true; }
    catch (InvalidOperationException) { return false; }
}
```

The errors:

```csharp
public void WithdrawBad(int amount)
    requires amount > 0 && Balance >= 0
    modifies this
    throws InvalidOperationException ensures Balance == old(Balance)   // error FV0003
{
    Balance -= amount;   // the state changes before the exception
    if (Balance < 0) throw new InvalidOperationException();
}

public void Close()
{
    throw new NotSupportedException();   // error FV0037: not declared
}

public void Forward(int amount)
    requires amount > 0
    modifies this
{
    Withdraw(amount);   // error FV0037: InvalidOperationException propagates and is not declared
}

public static void CallWithZero(Account a)
    modifies a
{
    try { a.Withdraw(0); }   // error FV0001: otherwise does not exempt from the proof
    catch (InvalidOperationException) { }
}
```

Programming errors (`IndexOutOfRangeException`, `NullReferenceException`, `DivideByZeroException`, overflows) are not declared: they must be proved impossible.

An exception that is not declared would invalidate every postcondition of the caller, so there is no permissive mode: progressive adoption goes through the scope of verification (`VerifyContracts`, `[NotVerified]`). See [Adopting Probatum](/Probatum/guides/adopting/).

## Interpolated strings

An exception message can use an interpolated string:

```csharp
if (amount > balance)
    throw new InvalidOperationException($"Insufficient balance: {balance}");
```

The text is never `null`, and nothing else is known of it, because the format of a number depends on the current culture. Even two evaluations of `$"{x}"` are not assumed to be equal.

- The holes are ordinary expressions: their obligations are proved, and their effects happen from left to right.
- A hole contains a `string`, a `bool`, a `char`, a `decimal` or an integer (`sbyte` to `ulong`). Other types, formats (`{x:F2}`) and alignments (`{x,10}`) are refused with `FV0049`.
- Contracts and `pure` members cannot use them: there, an expression always has the same value.

## Nullability

With `#nullable enable` (or `<Nullable>enable</Nullable>`), the nullable reference types of C# become **proved guarantees**. The warnings of the standard compiler become proof errors, and the known holes of nullable reference types are closed.

| Situation | Standard C# | Probatum |
| --- | --- | --- |
| dereference of an untested `string?` | warning | error `FV0029` `NullDereference` |
| `s!` | accepted without check | `s != null` must be proved (`FV0030`, `NullForgivingUnproven`) |
| `null!` | accepted | error `FV0030` `NullForgivingUnproven` |
| `new string[3]` | accepted, the elements are null | error `FV0032` `NonNullArrayNotInitialized` |
| non-nullable field not initialized by the constructor | warning | error `FV0031` `NonNullFieldNotInitialized` |

Non-nullable types spare you from writing `requires a != null` everywhere: a non-nullable parameter is an implicit precondition. A `T?` combines naturally with contracts:

```csharp
public static int Len(string s) => s.Length;

public static int LenOrZero(string? s)
    ensures s == null ==> result == 0
    => s == null ? 0 : s.Length;

public static int BangOk(string? s)
    requires s != null
    => s!.Length;   // ! is proved by the precondition
```

The errors:

```csharp
public static int LenBad(string? s) => s.Length;      // error FV0029
public static int Bang(string? s) => s!.Length;       // error FV0030
public static string Liar() => null!;                 // error FV0030
public static int ForwardBad(string? s) => Len(s);    // error FV0001: the parameter of Len is not nullable

public class Person
{
    public string Name;

    public Person() { }                               // error FV0031
}
```

:::note
The nullable analysis of the standard compiler still runs, and it does not read contracts: after `requires s != null`, a call `Len(s)` still gets the usual warning `CS8604`. Write `Len(s!)`: the verifier proves the `!`.
:::

### Flow attributes

Three attributes of `System.Diagnostics.CodeAnalysis` relax the non-nullable type of a parameter or a result, for `string` and `T` alike. What the member may leave `null`, the caller never assumes non-null:

| Attribute | Where | The member | The caller |
| --- | --- | --- | --- |
| `[AllowNull]` | parameter, except `out` | may receive `null`: nothing is assumed on entry | may pass `null` |
| `[MaybeNull]` | `ref` or `out` parameter, result | may give back `null` | does not know the value is non-null |
| `[MaybeNullWhen(b)]` | `ref` or `out` parameter of a member that returns a `bool` | may give back `null` when the result is `b`, and proves the value non-null otherwise (`FV0002` on the parameter) | knows the value is non-null when the result is not `b` |

```csharp
public static bool TryGet<T>([MaybeNullWhen(false)] out T value)
{
    value = default!;   // nothing to prove: the parameter may be null when the result is false
    return false;
}

public static int Caller()
{
    if (TryGet<string>(out string? s))
        return s.Length;   // fine: s is not null when TryGet returns true

    return 0;
}
```

A variable whose type excludes `null` cannot receive such a value: `TryGet(out string s)` and `out var s` are refused (`FV0030`), write `out string? s`. An override or an implementation cannot weaken the member it replaces: it receives `null` as soon as one of them allows it, and gives back `null` only where all of them do. `NotNull`, `NotNullWhen`, `NotNullIfNotNull`, `MemberNotNull` and `DisallowNull` are not read.

### Nullable value types

An arithmetic operator on a `T?` gives `null` as soon as an operand is `null`, and nothing is computed in this case: the overflow and the divisor are only checked when both values exist.

```csharp
public static decimal? Discount(decimal price, decimal? rate)
    requires 0 <= price
    requires rate != null ==> 0 <= rate && rate <= 1
    ensures rate != null ==> 0 <= result && result <= price
    => price * rate;
```

`x ??= e` only evaluates `e` when `x` is `null`. A conversion applies to the content: `(byte?)x` must fit in a `byte`, like `(byte)x`. A pattern like `n is > 0` is false when `n` is `null`, and `n.GetValueOrDefault(d)` is `n ?? d`.

### Arrays of non-nullable elements

To create an array of non-nullable elements, two forms are accepted: a collection expression (`["a", "b"]`), or the intrinsic `Arrays.Create<T>(int length, pure Func<int, T> init)`, which guarantees `result[i] == init(i)` for every `i`. Otherwise, use a `string?[]`.

```csharp
public static string FirstOfLiteral()
{
    string[] a = ["x", "y"];
    return a[0];
}

public static string FirstOfCreate(int n)
    requires n > 0
{
    string[] a = Arrays.Create(n, i => "item");
    return a[0];
}

public static string FirstOfNew()
{
    string[] a = new string[3];   // error FV0032: The elements of this non-nullable array are null
    return a[0];
}
```

The lambda given to `Arrays.Create` must be pure and total (`FV0020`, `LambdaNotPure`), see [Lambdas](/Probatum/language/boundaries/#lambdas-and-delegates).

### Outside of #nullable enable

A reference type outside of a `#nullable enable` context is treated as non-nullable (see [Known limits](/Probatum/reference/limits/)).
