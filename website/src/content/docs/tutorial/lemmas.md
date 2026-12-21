---
title: 6. Pure functions and lemmas
description: Define the total of a list of fines with a recursive pure function, find out why a loop over it cannot be proved, and prove a lemma by induction, then as a calc.
sidebar:
  order: 6
---

**Goal:** add up a member's fines with a loop, and prove that the loop computes the total defined by a recursive function.

## Define the total

The clearest definition of a total is recursive: the total of an empty list is 0; otherwise it is the first fine plus the total of the rest. Create `Ledger.cs`:

```csharp
namespace Lending;

public static class Ledger
{
    public static pure integer Total(seq<int> fines)
        decreases fines.Length
        => fines.Length == 0 ? 0 : fines[0] + Total(fines[1..]);

    public static integer Sum(int[] fines)
        ensures result == Total(fines[..])
    {
        integer total = 0;
        for (int i = 0; i < fines.Length; i++)
            invariant 0 <= i && i <= fines.Length
            invariant total == Total(fines[..i])
        {
            total += fines[i];
        }
        return total;
    }
}
```

New pieces:

- `Total` is a `pure` function: no side effect, it terminates, and contracts can call it. Its `decreases` clause proves that the recursion terminates, since each call works on a shorter sequence.
- `seq<int>` is an immutable mathematical sequence. `fines[1..]` is the sequence without its first element. In a contract, `fines[..]` is the content of the array as a sequence, and `fines[..i]` its first `i` elements.
- `integer` is the unbounded integer type, so `Sum` cannot overflow, however many fines there are. It is compiled as `System.Numerics.BigInteger`.

## Build

```
Ledger.cs(15,23): error FV0009: This loop invariant might not be maintained by the loop body (possible counterexample: fines.Length = 4688, total = 1, i = 4687)
```

`FV0009` is `InvariantMightNotBeMaintained`: from a state where the invariant holds, one iteration might break it. The loop is correct, so the problem is the proof.

The verifier knows `Total` by its definition, which it unfolds a couple of levels. The definition takes fines off the **front** of the sequence, and the loop adds them at the **back**: to go from `Total(fines[..i])` to `Total(fines[..(i + 1)])`, you need a fact about appending one element at the end. Unfolding the definition does not give it, at any depth. It needs a proof by induction.

## Prove a lemma

A **lemma** is a ghost method whose contract is a theorem: the `requires` are the hypotheses, the `ensures` the conclusion, and the body is the proof. Add it to `Ledger`, between `Total` and `Sum`:

```csharp
    public static lemma void TotalAppend(seq<int> fines, int fine)
        decreases fines.Length
        ensures Total(fines + [fine]) == Total(fines) + fine
    {
        if (fines.Length > 0)
        {
            assert (fines + [fine])[1..] == fines[1..] + [fine];
            TotalAppend(fines[1..], fine);
        }
    }
```

Read the body as a proof by induction on the length of `fines`:

- if `fines` is empty, the verifier unfolds `Total` and the result is immediate;
- otherwise, the assertion says that dropping the first element of `fines + [fine]` gives `fines[1..] + [fine]`, and the recursive call is the induction hypothesis on the shorter sequence `fines[1..]`. The `decreases` clause makes the induction well-founded.

Then use the lemma in the loop:

```csharp
        for (int i = 0; i < fines.Length; i++)
            invariant 0 <= i && i <= fines.Length
            invariant total == Total(fines[..i])
        {
            assert fines[..(i + 1)] == fines[..i] + [fines[i]];
            TotalAppend(fines[..i], fines[i]);
            total += fines[i];
        }
```

The assertion rewrites the next prefix as an append, and the call to the lemma gives its total. The build succeeds. The lemma and the assertion are ghost: the compiled loop is still a plain sum.

Write `fines[..(i + 1)]` with parentheses: in C#, `fines[..i + 1]` would read as `(..i) + 1`.

## Run it

Add a line to `Main`:

```csharp
        Console.WriteLine($"Total of the fines: {Ledger.Sum([225, 2000, 50])} cents");
```

```
Due on day 21, back on day 30: 9 days late
Fine for 9 days at 25 cents: 225 cents
Fine for 400 days at 25 cents: 2000 cents
Overdue on day 20: 2 loans
Total of the fines: 2275 cents
```

## Break the lemma

Remove the induction hypothesis, the recursive call `TotalAppend(fines[1..], fine);`:

```
Ledger.cs(11,17): error FV0002: This postcondition might not hold when 'Lending.Ledger.TotalAppend(Probatum.Contracts.seq<int>, int)' returns (possible counterexample: fine = 13506)
```

A lemma is checked like any method: without the induction step, its `ensures` (line 11) is not proved. A false or unproved lemma is never used silently. Put the call back.

## The same proof as a calculation

The proof of `TotalAppend` is short but dense. `calc` writes it as a chain of equalities, each checked on its own, with the justification of a step in braces:

```csharp
    public static lemma void TotalAppend(seq<int> fines, int fine)
        decreases fines.Length
        ensures Total(fines + [fine]) == Total(fines) + fine
    {
        if (fines.Length > 0)
        {
            calc {
                Total(fines + [fine]);
                == fines[0] + Total((fines + [fine])[1..]);
                == { assert (fines + [fine])[1..] == fines[1..] + [fine]; }
                   fines[0] + Total(fines[1..] + [fine]);
                == { TotalAppend(fines[1..], fine); }
                   fines[0] + Total(fines[1..]) + fine;
                == Total(fines) + fine;
            }
        }
    }
```

The build succeeds. A wrong step is reported on its own line. Drop `fines[0] +` from the line after the induction hypothesis:

```csharp
                == { TotalAppend(fines[1..], fine); }
                   Total(fines[1..]) + fine;
```

```
Ledger.cs(22,20): error FV0007: This calculation step might not hold (possible counterexample: fine = -1)
Ledger.cs(21,20): error FV0007: This calculation step might not hold (possible counterexample: fine = -2147471412)
```

`FV0007` is `CalcStepMightNotHold`. The broken line takes part in two steps, the one that leads to it (line 21) and the one that leaves it (line 22), and both fail. Put `fines[0] +` back.

## What you learned

- A `pure` function can define a value recursively and be used in contracts; `decreases` proves it terminates.
- The verifier unfolds a pure function only a few levels. A fact that needs induction needs a lemma.
- A lemma is a ghost method; calling it is using the theorem. A recursive call is the induction hypothesis.
- `calc` turns a proof into steps that are checked one by one.

More: [Proof statements and lemmas](/Probatum/language/proofs/) and [How the verifier sees a pure function](/Probatum/language/pure-and-ghost/#how-the-verifier-sees-a-pure-function).

**Next:** [7. Datatypes](/Probatum/tutorial/datatypes/)
