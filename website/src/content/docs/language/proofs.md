---
title: Proof statements and lemmas
description: assert and assume, lemmas and proof by induction, calc, assert by, and the forall statement.
sidebar:
  order: 7
---

Most proofs need nothing but contracts and loop invariants. When the solver does not find a proof on its own, you give it with the statements on this page. They are all ghost: erased by the compiler, with no cost at run time.

## assert

`assert P;` asks the verifier to prove `P` at this point (`FV0006`, `AssertionMightNotHold` otherwise). Once proved, `P` is assumed for the rest of the method: an `assert` also serves as a stepping stone for a difficult proof.

```csharp
public static int Stepwise(int x)
    requires 0 <= x && x <= 10
    ensures result <= 100
{
    int y = x * x;
    assert y <= 100;
    return y;
}
```

```csharp
public static void BadAssert(int x)
    requires 0 <= x && x < 1000
{
    assert x * 2 < 1000;   // error FV0006 (possible counterexample: x = 500)
}
```

## assume

`assume P;` admits `P` without proof. It opens the door to inconsistency: `assume false;` makes everything provable. Every `assume` therefore produces a warning (`FV0046`, `AssumeStatement`), and it should stay rare.

```csharp
public static void WithAssume(int x)
{
    assume x > 0;   // warning FV0046: This fact is assumed without proof
    assert x != 0;
}
```

See [Trust and soundness](/Probatum/reference/trust-and-soundness/).

## lemma

A lemma is a ghost method whose contract is a theorem: the `requires` clauses are the hypotheses, the `ensures` clauses the conclusion, and the body is the proof. Calling it means using the theorem. A proof by induction is written as a recursive call.

```csharp
public static pure integer Sum(integer n)
    requires n >= 0
    decreases n
    => n == 0 ? 0 : n + Sum(n - 1);

public static lemma void SumFormula(integer n)
    requires n >= 0
    decreases n
    ensures 2 * Sum(n) == n * (n + 1)
{
    if (n > 0) SumFormula(n - 1);   // induction hypothesis
}
```

A lemma cannot modify the heap (`FV0021`, `WriteInGhostContext`). A false lemma fails like any method: its postcondition might not hold (`FV0002`).

Without a lemma, the verifier only unfolds `Sum` twice (see [fuel](/Probatum/language/pure-and-ghost/#how-the-verifier-sees-a-pure-function)), so `assert Sum(100) == 5050;` fails with `FV0006`. The verifier does not evaluate calls on literal values.

## calc

`calc` chains equalities (or inequalities) that are checked one by one. A hint in braces justifies a step. A false step produces `FV0007` (`CalcStepMightNotHold`).

```csharp
public static lemma void SumStep(integer n)
    requires n >= 0
    ensures 2 * Sum(n + 1) == (n + 1) * (n + 2)
{
    calc {
        2 * Sum(n + 1);
        == 2 * (n + 1 + Sum(n));
        == 2 * (n + 1) + 2 * Sum(n);
        == { SumFormula(n); }
           2 * (n + 1) + n * (n + 1);
        == (n + 1) * (n + 2);
    }
}
```

## assert ... by

`assert P by { ... }` proves `P` with the help of the block, and the content of the block is not visible afterwards. This limits what the solver has to consider in the rest of the proof.

```csharp
public static void UseAssertBy()
{
    assert Sum(10) == 55 by { SumFormula(10); }
}
```

## The forall statement

The `forall` statement applies a reasoning to a whole range, and produces the corresponding `forall` fact:

```csharp
public static void AllFormulas(integer n)
    requires n >= 0
{
    forall k in 0..n + 1 ensures 2 * Sum(k) == k * (k + 1)
    {
        SumFormula(k);
    }
    assert 2 * Sum(n) == n * (n + 1);
}
```

Ranges are half-open: `0..n + 1` covers 0 to `n`. See [quantifiers](/Probatum/language/specification-types/#quantifiers).
