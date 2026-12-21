---
title: Local functions
description: A local function has no contract. Each call is replaced by its body, in the state of the call, so the effects on the captured variables are known exactly.
sidebar:
  order: 12
---

A local function has no contract. The verifier replaces each call by the body of the function, in the state of the call. The effects on the captured variables and on the fields are known exactly:

```csharp
public static int SumOfSquares(int a, int b)
    requires -100 <= a && a <= 100
    requires -100 <= b && b <= 100
    ensures result == a * a + b * b
{
    int sum = 0;
    void Add(int x) => sum += x * x;
    Add(a);
    Add(b);
    return sum;
}
```

The body is checked again for each call. An error is reported in the body, once, when at least one call can fail:

```csharp
public static int Scale(int x)
{
    static int Triple(int y) => 3 * y;   // error FV0028, because of Triple(x)
    Triple(2);
    return Triple(x);
}
```

## Rules

- In the body, `old(e)` is the value at the entry of the member. For a parameter of the function, it is the value received.
- A function that is never called does not run, so its body is not verified.
- A local function is not `pure`. A contract or a `pure` member cannot call it (`FV0018`), and `ghost` code cannot either.

## Not supported

These are refused with `FV0049`: a function that is recursive, generic, asynchronous or an iterator, one with a `ref`, `out` or `in` parameter, and one that is converted to a delegate. A member can contain at most 256 replaced calls.
