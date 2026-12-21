---
title: Arithmetic
description: Overflow, conversions and division in verified code, unchecked arithmetic, the unbounded integer type, the rounding of decimal, double and float, and mathematical arithmetic in contracts.
sidebar:
  order: 3
---

Compiled code keeps the semantics of C#, but the verifier requires the dangerous cases to be impossible.

| Operation in the code | Proof obligation | Diagnostic |
| --- | --- | --- |
| `+`, `-`, `*`, `++`, `--` on `int`, `long`... | no overflow | `FV0028` `OverflowPossible` |
| explicit conversion `(byte)x` | the value fits in the target type | `FV0028` `OverflowPossible` |
| `/`, `%` | the divisor is not zero, and no `MinValue / -1` | `FV0027` `DivisionByZero`, `FV0028` `OverflowPossible` |
| `unchecked(...)` | none: arithmetic modulo 2<sup>n</sup>, modelled exactly | none |
| `integer` | none: unbounded | none |
| `+`, `-`, `*`, `/`, `++`, `--` on `decimal` | the result is in the range of the type, even in `unchecked` | `FV0028` `OverflowPossible` |
| `/`, `%` on `decimal` | the divisor is not zero | `FV0027` `DivisionByZero` |
| `(int)x` for a `decimal x` | the integer part fits in the target type, even in `unchecked` | `FV0028` `OverflowPossible` |

```csharp
public static int AddBad(int a, int b) => a + b;   // error FV0028

public static int Div(int a, int b)
    requires a >= 0
    => a / b;                                       // error FV0027

public static byte ToByte(int x) => (byte)x;        // error FV0028

public static byte ToByteOk(int x)
    requires 0 <= x && x <= 255
    => (byte)x;
```

## Contracts are mathematical

In contracts and in ghost code, arithmetic is mathematical: `a + b` never overflows. A contract can therefore describe the exact value without precautions, and only the code has to avoid the overflow. The contract of `Mid` talks about the real average:

```csharp
public static int Mid(int lo, int hi)
    requires 0 <= lo && lo <= hi
    ensures result == (lo + hi) / 2
    => lo + (hi - lo) / 2;        // (lo + hi) / 2 would be refused
```

Written `(lo + hi) / 2` in the body, the same method fails with `FV0028`, with the counterexample `lo = 1073741824, hi = 1073741824`: the classic bug of binary search.

In the same way, a precondition can state that a sum fits, in terms of the mathematical sum:

```csharp
public static int Add(int a, int b)
    requires int.MinValue <= a + b && a + b <= int.MaxValue
    ensures result == a + b
    => a + b;
```

A `ghost int` variable or field is not bounded either, since it is ghost. A ghost value that is passed to a parameter or returned must fit in the declared type (`FV0028`).

## unchecked

`unchecked(...)` asks for modular arithmetic. There is nothing to prove, and the verifier models the result exactly:

```csharp
public static int Hash(int h, int x) => unchecked(h * 31 + x);

public static void Wrap()
{
    int m = int.MaxValue;
    assert unchecked(m + 1) == int.MinValue;
}
```

This rule differs from C# by default, where the context is `unchecked` and an overflow happens silently. Here, the semantics of the executable does not change: a verified program is simply a program that never overflows. Overflow is refused even in a `checked` context, where it would throw: the opt-out is `unchecked(...)`, explicit and local.

## integer

`integer` is the type of unbounded integers. It is compiled as `System.Numerics.BigInteger`, and its arithmetic has no overflow.

```csharp
public static integer Big(integer x)
    ensures result > x
    => x + 1;
```

## Division

`/` and `%` truncate toward zero, as in C#, in code and in contracts:

```csharp
public static void Truncation()
{
    assert -7 / 2 == -3;
    assert -7 % 2 == -1;
}
```

## decimal

A `decimal` has at most 28 or 29 significant digits, so its operators round. The verifier keeps the two values apart:

- in **compiled code**, `+`, `-`, `*` and `/` round their result, as they do at run time;
- in **contracts and ghost code**, the arithmetic is exact.

```csharp
public static void Third()
{
    decimal one = 1;
    decimal third = one / 3;
    assert 0 < third && third < 1;
    assert third * 3 == 1;        // error FV0006: third is rounded
}
```

The rounding keeps the order, which is enough for most business rules:

```csharp
public static decimal Discount(decimal price, decimal rate)
    requires 0 <= price
    requires 0 <= rate && rate <= 1
    ensures 0 <= result && result <= price
    => price * rate;
```

The error of a rounding is at most 10<sup>-28</sup> × (1 + |x|) for an exact result x, so a tolerance can be proved too:

```csharp
public static decimal Product(decimal a, decimal b)
    requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
    ensures result - a * b <= 0.000001m
    ensures a * b - result <= 0.000001m
    => a * b;
```

### Exact amounts

`ensures result == a + b` asks for a proof that nothing is rounded, and it fails for arbitrary values. It holds when the result is a whole number of cents, and the proof needs that number:

```csharp
public static decimal AddCents(decimal a, decimal b)
    requires exists long cents => a + b == cents / 100m
    ensures result == a + b
    => a + b;
```

In a class, a ghost field gives the number of cents:

```csharp
public class Purse
{
    private decimal _balance;
    private ghost long _cents;

    invariant _balance * 100 == _cents;
    invariant 0 <= _cents && _cents <= 1000000000;

    public pure decimal Balance => _balance;

    public bool Add(long cents)
        requires 0 < cents && cents <= 1000000
        modifies this
        ensures result ==> Balance == old(Balance) + cents / 100m
    {
        decimal amount = cents / 100m;
        if (_balance + amount > 10000000)
            return false;

        _balance += amount;
        _cents += cents;
        return true;
    }
}
```

This works up to 8 decimal places.

### Rules

- A result out of the range is refused with `FV0028`, even in `unchecked(...)`: `decimal` always throws an `OverflowException`.
- The condition of an `otherwise` guard runs, so its operations must be exact (`FV0028`). Otherwise, the guard and the precondition could disagree.
- The conversion from an integer is exact.
- A constant expression such as `1m / 3` has the rounded value that the compiler computes, even in a contract.
- `1.0m` and `1.00m` are the same value. Nothing is known of the members that show the scale: `ToString` is not pure, and `GetBits` has no contract (`FV0038`).
- `%` is exact, in the code and in the contracts. Its divisor must not be zero (`FV0027`), and the remainder has the sign of the dividend.
- The conversion to an integer type, `char` or an enum removes the digits after the point. The integer part must fit in the type (`FV0028`), even in `unchecked(...)`.
- The conversions between `decimal` and floating point are not supported (`FV0049`).

```csharp
// Rounds a price down to five cents.
public static decimal ToFiveCents(decimal price)
    requires 0 <= price && price <= 1000000
    ensures 0 <= result && result <= price
    => price - price % 0.05m;
```

## double and float

A value is a number with 53 or 24 significant bits, an infinity, or NaN. Unlike `decimal`, the operators have the same meaning in the contracts and in the code: they round, like the machine. `0.1 + 0.2 == 0.3` is false everywhere.

```csharp
public static double Discount(double price, double rate)
    requires 0 <= price && price <= 1000000
    requires 0 <= rate && rate <= 1
    ensures 0 <= result && result <= price
    => price * rate;
```

The compiler knows that the rounding keeps the order, that it does not change a number of the type, and that its error is small: at most `1.2e-16 * |x| + 1e-40` for `double`, and `6e-8 * |x| + 1e-40` for `float`.

### NaN and the infinities

A parameter can be NaN, which is different from itself. This proof fails:

```csharp
public static double Same(double x)
    ensures result == x      // FV0002: x can be NaN
    => x;
```

`requires !double.IsNaN(x)` makes it pass, and so does any comparison, like `requires 0 <= x`: every comparison with NaN is false. For the same reason, `!(x < y)` does not prove `x >= y`.

An addition or a multiplication has no obligation, because it never throws: a result that is too big is an infinity. Bounds on the operands prove that the result is a number, and `double.IsFinite(result)` states it.

### Bounds

The solver does not search for the exact numbers. Write the number that gives a bound, and the rounding cannot pass it:

```csharp
public static double Average(double a, double b)
    requires 0 <= a && a <= 100
    requires 0 <= b && b <= 100
    ensures 0 <= result && result <= 100
{
    double sum = a + b;
    assert sum <= 200;
    return sum / 2;
}
```

### Rules

- A divisor must be different from zero (`FV0027`). The result would depend on the sign of zero, which the compiler does not follow.
- The conversion to an integer type goes toward zero. The value must be a number whose integer part fits in the type (`FV0028`), even in `unchecked(...)`: C# does not specify the other results.
- The conversion from an integer is exact up to 2^53 for `double` and 2^24 for `float`. It rounds the bigger ones.
- `double.IsNaN`, `IsFinite`, `IsInfinity`, `IsPositiveInfinity` and `IsNegativeInfinity` work in contracts, and so do those of `float`. `Math` and `MathF` have [contracts in the prelude](/Probatum/language/boundaries/#math). The other members, like `Math.Sin`, need one (`FV0038`).
- `%`, and the conversions from and to `decimal` and `integer`, are not supported (`FV0049`).

## Array sizes

A negative array size is reported as `FV0028`. See [Known limits](/Probatum/reference/limits/).
