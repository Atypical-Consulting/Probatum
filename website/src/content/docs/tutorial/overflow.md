---
title: 2. Arithmetic without overflow
description: Compute a fine, meet the overflow check of int arithmetic, see why unchecked does not help, and fix the computation.
sidebar:
  order: 2
---

**Goal:** compute the fine for a late book, capped at 20 euros, and prove that the computation never overflows.

## Write the fine

A fine is a number of cents per late day, at most 100 cents a day, and never more than `MaxFine`. Add the constant and the method to `Fees.cs`:

```csharp
namespace Lending;

public static class Fees
{
    public const int MaxFine = 2_000;

    public static int LateDays(int dueDay, int returnDay)
        requires dueDay >= 0 && returnDay >= 0
        ensures result >= 0
        ensures returnDay <= dueDay ==> result == 0
        ensures returnDay > dueDay ==> result == returnDay - dueDay
    {
        if (returnDay <= dueDay)
            return 0;
        return returnDay - dueDay;
    }

    public static int Fine(int lateDays, int centsPerDay)
        requires lateDays >= 0
        requires 0 <= centsPerDay && centsPerDay <= 100
        ensures 0 <= result && result <= MaxFine
        ensures result == (lateDays * centsPerDay < MaxFine ? lateDays * centsPerDay : MaxFine)
    {
        int fine = lateDays * centsPerDay;
        return fine < MaxFine ? fine : MaxFine;
    }
}
```

The second `ensures` states the exact value: the daily rate times the late days, or `MaxFine` if that is more.

## Build

```
Fees.cs(24,20): error FV0028: The result might not fit in 'int' (possible counterexample: lateDays = 2147483647, centsPerDay = 100)
```

`FV0028` is `OverflowPossible`. In verified code, every `+`, `-` and `*` on `int` must be proved not to overflow. Nothing bounds `lateDays`, and a member who keeps a book for 2,147,483,647 days at 100 cents a day makes `lateDays * centsPerDay` too large for an `int`.

Plain C# would wrap around silently and return a negative fine. Probatum keeps the semantics of C#, but refuses to compile code where the wrap can happen.

## A fix that does not work

It is tempting to ask for wrapping arithmetic explicitly:

```csharp
        int fine = unchecked(lateDays * centsPerDay);
```

`unchecked(...)` is allowed: it says that wrapping is intended, and the verifier models the wrapped value exactly. The overflow error is gone, and two others take its place:

```
Fees.cs(21,17): error FV0002: This postcondition might not hold when 'Lending.Fees.Fine(int, int)' returns (possible counterexample: lateDays = 2147483647, centsPerDay = 100, fine = -100)
Fees.cs(22,17): error FV0002: This postcondition might not hold when 'Lending.Fees.Fine(int, int)' returns (possible counterexample: lateDays = 42949673, centsPerDay = 100, fine = 4)
```

The counterexamples now include the local variable `fine`, and they show the wrap: 2,147,483,647 × 100 wraps to -100, which breaks `0 <= result`, and 42,949,673 × 100 wraps to 4, which is not the fine promised by the second `ensures`.

This works because **contracts are mathematical**. The `lateDays * centsPerDay` in the `ensures` is the real product, which never overflows. The code must compute that value with machine integers; a contract does not have to worry about them.

## Fix it

Cap the number of days before multiplying. Past `MaxFine` days, the fine is at its maximum anyway, whatever the rate (or 0 if the rate is 0):

```csharp
    public static int Fine(int lateDays, int centsPerDay)
        requires lateDays >= 0
        requires 0 <= centsPerDay && centsPerDay <= 100
        ensures 0 <= result && result <= MaxFine
        ensures result == (lateDays * centsPerDay < MaxFine ? lateDays * centsPerDay : MaxFine)
    {
        int days = lateDays < MaxFine ? lateDays : MaxFine;
        int fine = days * centsPerDay;
        return fine < MaxFine ? fine : MaxFine;
    }
```

The build succeeds. `days * centsPerDay` is at most 2,000 × 100, which fits, and the solver proved that capping the days does not change the result.

Two other fixes would also have worked: a precondition that bounds `lateDays`, or the unbounded type `integer`. See [Arithmetic](/Probatum/language/arithmetic/).

## Run it

Add two lines to `Main`:

```csharp
        Console.WriteLine($"Due on day 21, back on day 30: {Fees.LateDays(21, 30)} days late");
        Console.WriteLine($"Fine for 9 days at 25 cents: {Fees.Fine(9, 25)} cents");
        Console.WriteLine($"Fine for 400 days at 25 cents: {Fees.Fine(400, 25)} cents");
```

```
Due on day 21, back on day 30: 9 days late
Fine for 9 days at 25 cents: 225 cents
Fine for 400 days at 25 cents: 2000 cents
```

## What you learned

- Overflow is a proof obligation (`FV0028`), with a counterexample that shows the input that overflows.
- `unchecked(...)` makes wrapping legal, but the postconditions still have to hold.
- Arithmetic in contracts is mathematical, so a contract can state the exact intended value.

**Next:** [3. Loops](/Probatum/tutorial/loops/)
