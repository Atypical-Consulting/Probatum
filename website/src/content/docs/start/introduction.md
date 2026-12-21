---
title: Introduction
description: What Probatum is, what it proves, what it does not prove, and how it compares with tests and with Dafny.
sidebar:
  order: 1
---

Probatum is a fork of [Roslyn](https://github.com/dotnet/roslyn), the C# compiler, with a formal verifier inside. You write specifications in your C# code (preconditions, postconditions, invariants, ghost code, lemmas) and the compiler proves them during the build with the [Z3](https://github.com/Z3Prover/z3) solver. A specification that cannot be proved is a compilation error, with a counterexample when the solver finds one.

The design follows [Dafny](https://dafny.org), in a syntax that is still C#.

```csharp
public static int Abs(int x)
    requires x != int.MinValue
    ensures result >= 0
    ensures result == x || result == -x
{
    return x < 0 ? -x : x;
}
```

Every caller of `Abs` must prove that `x != int.MinValue`. In exchange, it knows that the result is not negative, without reading the body of `Abs`.

:::caution[Experimental]
Probatum is experimental, and it is not a Microsoft product.
:::

## Three design ideas

- **It stays C#.** The new keywords are contextual: existing code compiles without change, and the syntax reuses what C# already has (ranges `..`, collection expressions `[...]`, `with`, pattern matching).
- **Verification is modular.** Each method is proved on its own, against the contracts of the methods it calls, never against their code.
- **Nothing remains at run time by default.** Contracts and ghost code are erased by the compiler. Only the `otherwise` guards remain, as run-time checks for callers that are not verified.

## What is proved

When `VerifyContracts` is on, the build proves, for every verified member:

- its contracts, at each call and at each return, inherited contracts included;
- the absence of null dereferences, indexes out of range, divisions by zero, arithmetic overflows and undeclared exceptions;
- the termination of loops and of recursive members;
- what it can change (`modifies`) and read (`reads`), including behind aliases.

The contracts also travel with the compiled assembly, so that another verified project can rely on them.

## What is not proved

A proof is only as good as what it starts from. Probatum does not prove:

- facts you admit with `assume` (each one produces a warning);
- the code of members marked `[NotVerified]` (their contract, if any, is trusted);
- the code of libraries described by `contracts for` blocks (those contracts are trusted);
- that your specification says what you meant. A contract that is too weak is proved just as easily as a good one.

[Trust and soundness](/Probatum/reference/trust-and-soundness/) lists everything a proof relies on. Some C# constructs are not supported in verified code yet (`async`, `yield`, floating point, `Span<T>` and others): see [Known limits](/Probatum/reference/limits/).

## Contracts and tests

A test runs your code on a few inputs. A proof covers every input allowed by the precondition, every interleaving of calls allowed by the contracts, and every object that could be an alias of another. The two are complementary: a proof says nothing about behaviour you did not specify, and tests remain the way to check that the specification is the one you want.

## Differences from Dafny

Probatum aims at the features of Dafny, with C# syntax and the .NET toolchain:

- The language is C#. You keep your projects, your libraries and your build. Verified and unverified code live in the same project.
- Classes can use class invariants and `owned` fields (in the style of Spec#), which are syntactic sugar over dynamic frames (in the style of Dafny).
- Libraries without contracts, including the .NET base class library, are described with `contracts for` blocks. Calling a member that has no contract from verified code is an error: the verifier never assumes an implicit contract.
- Some features of Dafny are out of scope in v1: modules with refinement, two-state predicates and the "such that" assignment (`:|`).

## Where to go next

- [Installation](/Probatum/start/installation/) adds the package to a project.
- [Your first proof](/Probatum/start/first-proof/) walks through a small bank account: prove it, break it, read the error, fix it.
- [The tutorial](/Probatum/tutorial/) builds a small lending library in eight lessons, one construct at a time.
- [The language](/Probatum/language/syntax/) section describes every construct.
