---
title: How it works
description: The pipeline from C# source to Z3 and back, and how the heap, integers, pure functions and collections are encoded.
sidebar:
  order: 5
---

This page is for the curious. You do not need it to write contracts.

## The pipeline

```
C# source ──► lexer and parser of Roslyn, extended  ──► syntax tree
          ──► binder of Roslyn, extended            ──► bound tree with bound contracts
          ──► desugaring
          ──► translation                            ──► intermediate verification language (IVL)
          ──► transformations of the IVL
          ──► verification conditions
          ──► SMT-LIB encoding, with an axiomatic prelude
          ──► Z3
          ──► diagnostics and counterexamples
          ──► emit of Roslyn, extended               ──► assembly without the ghost code
```

1. **Parsing and binding.** The contracts are parsed and bound as C# code, by the parser and the binder of Roslyn, extended. Contract syntax errors (`CS9900`) and the errors that need no proof (such as `ResultInVoidMethod` or `MissingContract`) are reported here.
2. **Desugaring.** Class invariants and `owned` fields become a `Valid()` predicate and a `Repr` frame. `foreach` becomes `while`. Inherited contracts are added to overrides and implementations, and non-nullable parameters become implicit preconditions.
3. **Translation.** Each member is translated from the bound tree to an intermediate verification language.
4. **Transformations.** A call becomes "assert the precondition, forget the frame, assume the postcondition". A loop is cut at its invariant. The program is then put in a form where each variable is assigned once.
5. **Verification conditions.** The weakest precondition of the program gives the formulas to prove. Well-formedness (indexes, divisions, preconditions inside contracts) is checked as separate conditions from correctness, for precise messages.
6. **Solver.** The conditions are written as SMT-LIB text and sent to a Z3 process, one query per member.
7. **Diagnostics.** Each failed condition carries a label that maps back to a position in the source. When the solver gives a model, its values are translated back to the names of the source variables: the counterexample.
8. **Emit.** The compiled assembly does not contain the ghost code. The `otherwise` guards are generated as code. The contracts are stored in the assembly, as text, in an attribute that other projects read.

The intermediate language, the verification conditions and the SMT layer do not depend on Roslyn: they are separate libraries, tested on their own.

## Encodings

- **Heap.** One map from (reference, field) to value per type of field, a predicate for allocation, and arrays as a reference plus an index. There is a single encoding of the heap, dynamic frames; class invariants and `owned` are translated to it before this step.
- **Integers.** `integer` and all arithmetic in contracts are mathematical integers. Machine integers are mathematical integers with range assumptions and non-overflow obligations. `unchecked` is modular arithmetic expressed on mathematical integers.
- **Pure functions.** SMT functions, with definition axioms guarded by a layered fuel: 2 levels by default, `[Fuel(n)]` per function, and 0 for `opaque` outside of `reveal`.
- **`seq`, `set`, `multiset`, `map`.** An axiomatization specific to the project. Each axiom is documented, and has a test that fails without it.
- **Triggers.** Chosen automatically for the quantifiers of the source; given explicitly for every axiom of the prelude.

## Determinism

The same input gives the same output:

- the solver runs with a fixed random seed;
- it has a resource limit counted in its own steps (`rlimit`), never a time limit;
- each member is verified in isolation;
- the generation uses stable iteration orders.

When the solver answers "unknown" because it reached the limit, the member gets `FV0041`. When it answers "unknown" because the problem is outside of what it can decide completely (quantifiers), the condition is reported as failed, with a counterexample marked "possible".

## Seeing the translation

The compiler flags `contractsDumpIvl` and `contractsDumpSmt` write the intermediate language and the SMT-LIB query of each member to a folder. See [Reading a failed proof](/Probatum/guides/reading-errors/#look-at-the-translation).

## In the repository

| Folder | Content |
| --- | --- |
| [`docs/contracts`](https://github.com/Atypical-Consulting/Probatum/tree/features/contracts/docs/contracts) | specification of the language, architecture and decisions (in French) |
| [`src/Compilers/CSharp/Portable/Verification`](https://github.com/Atypical-Consulting/Probatum/tree/features/contracts/src/Compilers/CSharp/Portable/Verification) | desugaring and translation of C# to the intermediate language |
| [`src/Verifier`](https://github.com/Atypical-Consulting/Probatum/tree/features/contracts/src/Verifier) | intermediate language, verification conditions, SMT encoding and solver, prelude |
| [`src/Verifier/Tests`](https://github.com/Atypical-Consulting/Probatum/tree/features/contracts/src/Verifier/Tests) | acceptance and soundness suites, unit tests |
