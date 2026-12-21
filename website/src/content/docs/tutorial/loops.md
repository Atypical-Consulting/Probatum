---
title: 3. Loops
description: Count the overdue loans with a while loop, give it an invariant and a termination measure, and see what the verifier knows after a loop.
sidebar:
  order: 3
---

**Goal:** count the loans that are overdue on a given day, and prove that the count is exact.

## Write the loop

Create `Overdue.cs`. It takes the due days of the current loans and the current day:

```csharp
namespace Lending;

public static class Overdue
{
    public static int Count(int[] dueDays, int today)
        ensures 0 <= result && result <= dueDays.Length
        ensures result == count k in 0..dueDays.Length => dueDays[k] < today
    {
        int n = 0;
        int i = 0;
        while (i < dueDays.Length)
            invariant 0 <= i && i <= dueDays.Length
            invariant n == count k in 0..i => dueDays[k] < today
            decreases dueDays.Length - i
        {
            if (dueDays[i] < today)
                n++;
            i++;
        }
        return n;
    }
}
```

New pieces:

- `count k in 0..dueDays.Length => dueDays[k] < today` is a **comprehension**: the number of indexes `k` in the range for which the condition holds. Ranges are half-open, like C# ranges: `0..n` covers 0 to n - 1.
- `invariant` states what is true each time the loop tests its condition. Here: `i` stays in bounds, and `n` is the number of overdue loans among the first `i`.
- `decreases` gives a **measure** that gets smaller at each iteration and cannot go below 0. It proves that the loop terminates.

## Build and run

The build succeeds. Add a line to `Main`:

```csharp
        Console.WriteLine($"Overdue on day 20: {Overdue.Count([3, 10, 25, 40], 20)} loans");
```

```
Due on day 21, back on day 30: 9 days late
Fine for 9 days at 25 cents: 225 cents
Fine for 400 days at 25 cents: 2000 cents
Overdue on day 20: 2 loans
```

## How the loop is proved

The verifier never runs the loop, and never unrolls it. It checks three things:

1. The invariant holds before the first iteration: with `i = 0` and `n = 0`, the count over an empty range is 0.
2. From **any** state where the invariant and the condition `i < dueDays.Length` hold, one iteration restores the invariant.
3. After the loop, it knows only the invariant and that the condition is false: `i == dueDays.Length`, so `n` is the count over the whole array. That is the postcondition.

Step 2 is why the invariant has to say everything the loop needs. The verifier forgets everything else about the variables that the loop changes.

## Break it

Delete the second invariant, the one about `n`:

```csharp
        while (i < dueDays.Length)
            invariant 0 <= i && i <= dueDays.Length
            decreases dueDays.Length - i
```

Build:

```
Overdue.cs(16,17): error FV0028: The result might not fit in 'int' (possible counterexample: dueDays.Length = 1, today = 1, n = 2147483647, i = 0)
Overdue.cs(6,17): error FV0002: This postcondition might not hold when 'Lending.Overdue.Count(int[], int)' returns (possible counterexample: dueDays.Length = 0, today = 1, n = -1, i = 0)
Overdue.cs(7,17): error FV0002: This postcondition might not hold when 'Lending.Overdue.Count(int[], int)' returns (possible counterexample: dueDays.Length = 4, today = 1, n = 4, i = 4)
```

## Read the errors

All three come from the same cause: the verifier knows nothing about `n` inside or after the loop.

- Line 16 is `n++`. The counterexample has `n = 2147483647` at `i = 0`. No execution reaches that state, but the invariant does not exclude it, so the verifier must consider it, and `n++` would overflow.
- Line 6 is `ensures 0 <= result && result <= dueDays.Length`. After the loop, `n` can be any value, here `-1`.
- Line 7 is the `count` postcondition. With four loans and `n = 4`, the counterexample does not say what the due days are: any array where fewer than four are overdue breaks it.

This is the most frequent error with loops: a missing or too weak invariant does not make the loop fail, it makes what comes **after** the loop fail. When a postcondition fails after a loop, look at the invariant first.

Put the invariant back, and the build succeeds.

## Break the termination

Delete `i++;` from the body:

```csharp
        {
            if (dueDays[i] < today)
                n++;
        }
```

```
Overdue.cs(14,23): error FV0014: Termination cannot be proven: the measure might not decrease at each iteration (possible counterexample: dueDays.Length = 1, today = -2147465060, n = 1, i = 0)
```

`FV0014` is `TerminationMightFail`, reported on the `decreases` clause. With `i` unchanged, `dueDays.Length - i` does not decrease, and the loop would run forever. Put `i++;` back.

In a loop this simple, the verifier can often infer the measure on its own; see [Loops and termination](/Probatum/language/loops-and-termination/#termination).

## What you learned

- A loop is proved through its invariant: on entry, for one iteration, and after the loop.
- After a loop, the verifier knows only the invariant and the negated condition.
- `decreases` proves termination; a comprehension such as `count` describes what a loop computes.

**Next:** [4. A class with an invariant](/Probatum/tutorial/class-invariant/)
