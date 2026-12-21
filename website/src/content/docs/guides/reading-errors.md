---
title: Reading a failed proof
description: The parts of a verification error, where each error is reported, what counterexamples mean, why a solver that gives up is an error, and what to do next.
sidebar:
  order: 2
---

A failed proof is a compilation error. This page explains how to read one and how to make progress.

## Anatomy of an error

```
Account.cs(26,17): error FV0011: The invariant of 'Bank.Account' might not hold on exit (possible counterexample: amount = 1000001)
```

| Part | Meaning |
| --- | --- |
| `Account.cs(26,17)` | the position of the proof obligation (see below) |
| `FV0011` | the code of the diagnostic; the [diagnostics reference](/Probatum/reference/diagnostics/) lists them all |
| `The invariant of 'Bank.Account' might not hold on exit` | what could not be proved |
| `possible counterexample: amount = 1000001` | values for which the solver found the condition false |

"Might not hold" is deliberate: the verifier did not find a proof. Most of the time the code or the contract is wrong; sometimes the proof needs help (see [Help the solver](#help-the-solver)).

The errors of the verifier cannot be suppressed with `#pragma warning disable` or `NoWarn`: an error that could be hidden would be a proof accepted without being true.

## Where each error is reported

- A **precondition**: at the call site. A non-nullable parameter is an implicit precondition, so passing a value that might be null is reported there too. The diagnostic also carries the location of the clause concerned, for the tools that show related locations.
- A **postcondition**, a **loop invariant**, the **constraint of a subset type**: on the clause that fails.
- A **class invariant on exit**: on the signature of the method.
- A **construct outside of v1** (`FV0049`): on the signature of the member or on the statement; the rest of the member is not analyzed.
- **Everything else**: on the statement or the expression concerned.

## Counterexamples

When the solver finds a state where the condition is false, the message ends with `possible counterexample:` and the values of the variables of the source: parameters, locals, and terms such as `a.Length` or `s.Length`.

```
error FV0028: The result might not fit in 'int' (possible counterexample: lo = 1073741824, hi = 1073741824)
```

Read it as a test case that the proof could not exclude. Replay it in your head, or in a unit test, against the code and the contract.

The counterexample is "possible" because it describes a state that the solver could not rule out, not an execution it ran. With quantifiers in the contracts, the solver may stop before it can be sure that the state is real. A counterexample can also be partial: it shows the variables of the source, not the fields of every object. Some errors have no counterexample at all.

## A solver that gives up is an error

The solver works with a resource limit counted in its own steps, not in seconds, so the result is the same on every machine. When it reaches the limit, the member gets `FV0041` (`VerificationResourceExceeded`), reported once for the member:

```
error FV0041: The proof of '...' exceeded the resource limit of the solver
```

This is never treated as a success. The program may be correct, but it is not proved. See [Help the solver](#help-the-solver).

When the solver cannot be started, or is not the pinned version (Z3 5.5.0), the error is `FV0050` (`SolverNotAvailable`), with the reason:

```
error FV0050: The solver cannot be started: '/bin/echo' is not Z3 5.5.0: --version
```

See [Installation](/Probatum/start/installation/#the-solver).

## What to do, by kind of error

**A postcondition fails (`FV0002`).** Check the counterexample against the body. If the body is right, the missing fact is often upstream: a precondition that is missing, a loop invariant that is too weak (the most frequent case), or a callee whose `ensures` does not say enough. The verifier only knows a callee by its contract.

**A precondition fails at a call (`FV0001`).** The caller does not establish it. Add a test before the call, a `requires` to the caller, or a stronger `ensures` to the code that produces the argument.

**A loop invariant fails (`FV0008`, `FV0009`).** On entry: the invariant is false before the first iteration. Maintained: from an arbitrary state where the invariant and the condition hold, one iteration breaks it. Often the invariant needs a bound (`i <= n`) or a fact about what the loop has not changed. See [How a loop is verified](/Probatum/language/loops-and-termination/#how-a-loop-is-verified).

**A frame error (`FV0016`, `FV0017`), or a postcondition about another object fails.** Look for aliasing: two parameters may be the same object unless a `requires` says otherwise. See [Aliasing](/Probatum/language/frames/#aliasing).

**Overflow (`FV0028`).** Either bound the inputs with `requires`, rewrite the computation (`lo + (hi - lo) / 2`), use `integer`, or ask for modular arithmetic with `unchecked(...)` if wrapping is intended.

**Missing contract (`FV0038`).** Write a `contracts for` block, or move the call to a `[NotVerified]` member. See [Libraries and assemblies](/Probatum/language/boundaries/).

**After a fix, a new error appears.** Fixing one error can reveal another further down the same member. Build again after each fix.

## Help the solver

When the program is right but the proof does not go through (an `assert` or a postcondition that you know to be true, or `FV0041`):

- **State intermediate facts** with `assert`. Each proved `assert` is assumed afterwards, and splits the proof into smaller steps.
- **Prove a lemma** for a property that needs induction, and call it where the fact is needed. Use `calc` to check a chain of equalities step by step.
- **Limit the context** with `assert P by { ... }`: the facts used inside the block do not leak into the rest of the proof.
- **Hide large definitions** with `opaque` and `reveal` them only where needed.
- **Give a trigger** to a quantifier that has none (`FV0047`), with `[trigger ...]`.
- **Split the method.** Each method is proved on its own, against the contracts of the others.

See [Proof statements and lemmas](/Probatum/language/proofs/).

## Look at the translation

For a hard case, the compiler can write the intermediate language and the SMT-LIB query of each member to a folder. Add the feature flags to the project:

```xml
<PropertyGroup>
  <Features>contractsDumpIvl=$(MSBuildProjectDirectory)/obj/ivl;contractsDumpSmt=$(MSBuildProjectDirectory)/obj/smt</Features>
</PropertyGroup>
```

Each member gets one `.ivl` and one `.smt2` file, named after the member. The `.smt2` file can be given to Z3 5.5.0 directly. See [How it works](/Probatum/reference/how-it-works/).
