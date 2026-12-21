---
title: Trust and soundness
description: What a proof relies on, what is trusted without proof, and why a solver that gives up is always an error.
sidebar:
  order: 3
---

The rule that comes before everything else in Probatum: **an accepted proof is true**. A verifier that accepts a wrong program is worse than no verifier. Each design decision favours soundness first, then the readability of contracts, before the convenience of adoption. The goal is that no proof relies on an implicit assumption.

This page lists what a proof does rely on, so that you can review it.

## What is trusted

| Source of trust | What is assumed | How to see it |
| --- | --- | --- |
| `assume P;` | `P`, without proof. `assume false;` makes everything provable. | warning `FV0046` on each one |
| `[NotVerified]` | the contract of the member, if it has one; its body is not checked | the attribute in the source |
| `contracts for` blocks | the contracts of library members; they are not proved against the code of the library | the blocks in the source and in the packages of contracts you reference |
| the prelude | the contracts that ship with the verifier (members of `object`, `string.Length` and the indexer of `string`, arrays, constructors of the exceptions of `System`) | `Probatum.Contracts` |
| referenced assemblies | the contracts that travel with the assemblies you reference | the projects and packages you reference |
| the toolchain | the compiler, the translation to the solver, and Z3 5.5.0 | the version of the package |

A wrong `contracts for` contract is a source of inconsistency, like an `assume`. Two contracts assumed together could contradict each other, which is why a member can only have one out-of-band contract.

The verifier never assumes an implicit contract: calling a member without a contract from verified code is an error (`FV0038`). This is the guarantee that a proof relies on nothing hidden.

## What is never trusted

- **A solver that gives up.** When Z3 reaches its resource limit, the result is `FV0041` (`VerificationResourceExceeded`), an error. It is never treated as a success.
- **A solver of another version.** The compiler checks the version of the executable and refuses anything other than Z3 5.5.0 (`FV0050`).
- **An expression in error.** An expression that the compiler refused is never translated for the solver.
- **An imported contract that cannot be read.** It makes the member unusable, instead of being ignored. A contract that mentions an element the client cannot see also makes the member unusable (`FV0049`), never silently weaker.
- **A suppression.** The errors of the verifier are not configurable: `#pragma warning disable`, `NoWarn` and `.editorconfig` severities do not hide them. Only the warnings (`FV0046`, `FV0047`, `FV0048`) can be suppressed.

## Choices that favour soundness

- **Unsupported means refused.** A construct outside of v1 is an error in verified code (`FV0049`), not something silently skipped. The verifier prefers to refuse a correct program than to accept a wrong one.
- **Exceptions must be declared.** An undeclared exception would invalidate every postcondition of the caller. There is no permissive mode; adoption goes through the scope (`VerifyContracts`, `[NotVerified]`).
- **No implicit contract** for code without one.
- **Overflow is forbidden** in compiled code, except in `unchecked(...)`, which is modelled exactly.
- **Nullable reference types are proved**, and their known holes (`!`, `null!`, `new string[n]`, uninitialized fields) are closed.

## Stable proofs

A proof that passes must pass at every build. The verifier:

- fixes the random seed of the solver;
- uses a deterministic resource limit, counted in solver steps, rather than a time limit;
- verifies each member in isolation, with one query per member.

The same source gives the same result on every machine, whatever its speed or load.

## How the project checks itself

The repository tests the verifier against its own soundness:

- an acceptance suite, where every expected diagnostic is marked in the source and the set of diagnostics must match exactly;
- a soundness suite of adversarial programs that try to prove something false;
- a consistency check that adds `assert false;` at the end of every proved method and at the head of every loop, and expects each one to fail;
- mutation testing of the proved methods;
- random programs that are executed and then verified: nothing that the execution contradicts may be proved;
- the whole suite with several random seeds, which must give the same results;
- one test for each axiom of the prelude, which fails without it.

A soundness hole that is found always leads to a new case in the soundness suite, in the same change as the fix.
