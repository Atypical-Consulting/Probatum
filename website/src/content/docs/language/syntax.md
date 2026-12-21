---
title: Syntax and principles
description: Where clauses go, how they are read, the contextual keywords, the new tokens, and the rules that apply to every construct.
sidebar:
  order: 1
---

This page gives the rules that apply to every construct of the specification language. The following pages describe each construct.

## Where clauses go

Contract clauses come after the signature and after any `where` constraints, before the body `{ ... }` or `=> ...`. They take no semicolon, except on a member without a body (an interface member, a member of a `contracts for` block).

```csharp
public static T First<T>(T[] a) where T : notnull
    requires a.Length > 0
    => a[0];
```

## Clauses are read in order

Clauses are read in order, and each one must be **well formed**: no index out of range, no division by zero, no call whose precondition is false. To prove it, a clause may rely on the clauses before it.

```csharp
public static int IndexOf(int[] a, int x)
    ensures -1 <= result && result < a.Length
    ensures result >= 0 ==> a[result] == x   // a[result] is safe thanks to the previous line
{
    for (int i = 0; i < a.Length; i++)
        invariant 0 <= i && i <= a.Length
    {
        if (a[i] == x) return i;
    }
    return -1;
}
```

## Compiled code and ghost code

Everything that only serves the proof is **ghost**: contracts, `ghost` variables and methods, lemmas, mathematical types. Ghost code is erased by the compiler and can never influence the compiled code. See [Pure functions and ghost code](/Probatum/language/pure-and-ghost/).

## Arithmetic

- In contracts and ghost code, arithmetic is **mathematical**: `a + b` never overflows. A `ghost int` variable or field is therefore not bounded.
- In compiled code, every overflow must be **proved impossible**, except inside `unchecked(...)`, which is modelled exactly as modular arithmetic.
- `/` and `%` truncate toward zero, as in C#, everywhere.

See [Arithmetic](/Probatum/language/arithmetic/).

## Modularity

A call `M(x)` is verified in three steps: prove the precondition of `M`, forget everything that `M` is allowed to modify (its `modifies` clause), then assume its postcondition. The body of `M` is never consulted, except for pure functions, whose body can be unfolded (2 levels by default).

## Contextual keywords

No reserved keyword is added. Every new word is **contextual**, like `where` or `await`: it has a special meaning only at one position, and remains usable as an identifier everywhere else.

| Words | Position where they are recognized |
| --- | --- |
| `requires`, `ensures`, `modifies`, `reads`, `decreases`, `throws`, `otherwise` | between a signature and its body |
| `invariant` | between a loop header and its body, or as a class member |
| `pure`, `ghost`, `lemma`, `opaque`, `owned`, `closed` | among the modifiers |
| `assert`, `assume`, `reveal`, `calc`, `forall` | at the start of a statement |
| `result`, `old`, `fresh`, `unchanged`, `forall`, `exists`, `sum`, `count`, `min`, `max` | in a contract or ghost expression |
| `type` | declaration at namespace level |
| `contracts for` | declaration at namespace level |

New tokens: `==>` and `<==>`. No valid C# sequence produces these tokens today, so adding them breaks nothing.

## Resolved ambiguities

- **Statement or call.** If a method named `assert` (or `assume`, `reveal`) is visible, `assert(x);` remains a method call, with the warning `FV0048` (`ContractKeywordShadowed`).

  ```csharp
  [NotVerified]
  public static class Legacy
  {
      static void assert(bool condition) { }

      public static void Run()
      {
          assert(true);   // warning FV0048: a call, not the contract statement
      }
  }
  ```

- **`=>` in a clause.** It never introduces a lambda without parentheses. At the level of a clause, it ends the clause and opens the expression body. After `in <range>`, it is the arrow of a quantifier. A lambda in a contract is written with parentheses: `(x) => ...`.
- **`result`.** In an `ensures`, it always denotes the returned value. A parameter or local variable with the same name is an error (`FV0045`, `ResultIsAmbiguous`).
- **`is T` before a block body.** The C# rule applies: a `{` after the type of a pattern opens a property pattern. So `ensures result is T` followed by a body `{ ... }` is a syntax error. Write the clause in parentheses, or use an expression body:

  ```csharp
  public static Shape Make()
      ensures (result is Shape.Dot)
  {
      return new Shape.Dot();
  }
  ```

## Enabling the syntax

The syntax is behind the compiler flag `-features:contracts` or `LangVersion=preview`. Without either, the compiler of Probatum behaves exactly like Roslyn. In a project, `<VerifyContracts>true</VerifyContracts>` sets the flag and turns on the proofs; `LangVersion=preview` alone enables the syntax but does not prove anything. See the [MSBuild reference](/Probatum/reference/msbuild/).
