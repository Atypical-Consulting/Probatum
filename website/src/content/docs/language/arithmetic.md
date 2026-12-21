---
title: Arithmetic
description: Overflow, conversions and division in verified code, unchecked arithmetic, the unbounded integer type, and mathematical arithmetic in contracts.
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

## Not supported

Floating point (`float`, `double`) and `decimal` are not supported in verified code in v1 (`FV0049`, `NotSupportedInVerifiedCode`). A negative array size is reported as `FV0028`. See [Known limits](/Probatum/reference/limits/).
