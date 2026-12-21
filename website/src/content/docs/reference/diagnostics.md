---
title: Diagnostics
description: Every diagnostic of the verifier, with its code, name, severity, message and a hint to fix it.
sidebar:
  order: 1
---

The names and codes of the diagnostics are stable. Errors stop the build and cannot be suppressed. Warnings do not prevent the proof. Any construct outside of the scope of v1 also produces `FV0049` (`NotSupportedInVerifiedCode`).

In the messages, `{0}` and `{1}` stand for the name of a member, a type or a reason. A message may end with `(possible counterexample: ...)`: see [Reading a failed proof](/Probatum/guides/reading-errors/#counterexamples).

## Contracts and inheritance

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0001` | `PreconditionMightNotHold` | error | The precondition of '{0}' might not hold here | Reported at the call site. Establish the precondition before the call, or require it from your own caller. |
| `FV0002` | `PostconditionMightNotHold` | error | This postcondition might not hold when '{0}' returns | Reported on the clause. Check the counterexample; a loop invariant may be too weak, or a callee's `ensures` may not say enough. |
| `FV0003` | `ExceptionalPostconditionMightNotHold` | error | This postcondition might not hold when '{0}' throws | The `ensures` of a `throws` clause is false when the exception is thrown. Check the state changes before the `throw`. |
| `FV0004` | `InheritedPostconditionMightNotHold` | error | A postcondition inherited from '{0}' might not hold | An override or an implementation violates the contract of its base or interface. |
| `FV0005` | `OverridePreconditionTooStrong` | error | This precondition is not implied by the precondition of '{0}' | An override can only weaken `requires`. Make it implied by the base precondition. |

## Proof statements

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0006` | `AssertionMightNotHold` | error | This assertion might not hold | Add the missing facts before it, or a lemma. |
| `FV0007` | `CalcStepMightNotHold` | error | This calculation step might not hold | Split the step or justify it with a hint `{ Lemma(...); }`. |
| `FV0046` | `AssumeStatement` | warning | This fact is assumed without proof | Every `assume` is trusted. Replace it with a proof when you can. |
| `FV0047` | `NoTriggerFound` | warning | No trigger was found for this quantifier: its proof may be slow or unstable | Give a trigger with `[trigger ...]`, or rewrite the quantifier around a function call. |

## Loops and termination

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0008` | `InvariantMightNotHoldOnEntry` | error | This loop invariant might not hold on entry | The invariant is false before the first iteration. |
| `FV0009` | `InvariantMightNotBeMaintained` | error | This loop invariant might not be maintained by the loop body | From any state where the invariant and the condition hold, one iteration breaks it. Strengthen the invariant. |
| `FV0010` | `CollectionModifiedDuringIteration` | error | The collection might be modified during its iteration | Do not modify a collection, array included, inside its `foreach`. |
| `FV0014` | `TerminationMightFail` | error | Termination cannot be proven: {0} | Give a `decreases` measure that is bounded below and decreases at each iteration or call. |
| `FV0015` | `DecreasesStarNotAllowed` | error | 'decreases *' is only allowed in an impure method that is itself declared 'decreases *' | Declare the method `decreases *` too, or prove termination. |

## Classes

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0011` | `InvariantMightNotHoldOnExit` | error | The invariant of '{0}' might not hold on exit | Reported on the signature. Restore the class invariant before every exit of the public method. |
| `FV0012` | `InvariantMightNotHoldAtCall` | error | The invariant of '{0}' might not hold at this call | Restore the invariant before calling a public method on `this`. |
| `FV0013` | `OwnedObjectEscapes` | error | The owned object '{0}' escapes from its owner | Do not return or store an `owned` object; return a copy or a model. |

## Heap and purity

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0016` | `ModifiesViolation` | error | This write might be outside of the 'modifies' clause | Add the object to `modifies`, or prove it is fresh or distinct from the objects you may not modify. |
| `FV0017` | `ReadsViolation` | error | This read might be outside of the 'reads' clause | Add the object to the `reads` clause of the pure function. |
| `FV0018` | `ImpureCallInContract` | error | '{0}' is not pure and cannot be used in a specification | Mark the member `pure`, or use a pure property instead. In a `contracts for` block, write `pure` on the method. |
| `FV0019` | `WriteInPureMethod` | error | A pure method cannot write to the heap | Remove the write, or remove `pure`. |
| `FV0020` | `LambdaNotPure` | error | This lambda might not be pure and total: {0} | The lambda given to a `pure Func` must not write and must not fail. The message gives the reason. |

## Ghost code

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0021` | `WriteInGhostContext` | error | Ghost code cannot write to the compiled state | A lemma or ghost code may only write ghost state. |
| `FV0022` | `GhostInCompiledCode` | error | '{0}' is ghost and cannot be used in compiled code | Compiled values cannot depend on ghost values, including in `otherwise` conditions. |
| `FV0023` | `QuantifierNotCompilable` | error | An unbounded quantifier cannot be used in compiled code | Bound the quantifier with a range `in a..b`, or use it only in contracts and ghost code. |

## Well-formedness

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0024` | `IndexOutOfRange` | error | The index might be out of range | In code or in a contract. Prove the bounds; an earlier clause can establish them. |
| `FV0025` | `KeyNotInMap` | error | The key might not be in the map | Prove `k in m` before `m[k]`. |
| `FV0026` | `EmptyRangeInMinMax` | error | The range of '{0}' might be empty | `min` and `max` need a non-empty range. |

## Arithmetic

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0027` | `DivisionByZero` | error | The divisor might be zero | Prove the divisor is not zero, with a test or a `requires`. |
| `FV0028` | `OverflowPossible` | error | The result might not fit in '{0}' | Bound the inputs, rewrite the computation, use `integer`, or use `unchecked(...)` if wrapping is intended. Also reported for a narrowing conversion and a negative array size. |

## Nullability

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0029` | `NullDereference` | error | This dereference might be a null dereference | Test for `null`, or require non-null. Also for `x.Value` on a `T?`. |
| `FV0030` | `NullForgivingUnproven` | error | This expression might be null | The `!` operator must be justified by a proof that the value is not null. `null!` never is. |
| `FV0031` | `NonNullFieldNotInitialized` | error | The non-nullable field '{0}' might be null when the constructor returns | Initialize the field in every constructor, or make it nullable. |
| `FV0032` | `NonNullArrayNotInitialized` | error | The elements of this non-nullable array are null | Use a collection expression or `Arrays.Create`, or an array of a nullable type. |

## Subset types and datatypes

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0033` | `SubsetConstraintViolation` | error | The value might not satisfy the constraint of '{0}' | Prove the constraint of the subset type at the assignment, argument or return. |
| `FV0034` | `SubsetTypeMayBeEmpty` | error | No witness was found for '{0}' | The type may be empty. Check the predicate. |
| `FV0035` | `MatchNotExhaustive` | error | The switch might not cover every case | Cover every case of the `closed` type, or add a `requires` that excludes the missing ones. |
| `FV0036` | `ClosedTypeExtended` | error | '{0}' is closed and can only be extended by its nested types | Declare the subclass inside the `closed` type. |

## Exceptions

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0037` | `UndeclaredException` | error | '{0}' might be thrown and is not declared | Declare it with `throws` or `otherwise`, catch it, or prove it cannot happen. Also for a cast that can fail (prove it with `is`). |

## Scope and boundaries

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0038` | `MissingContract` | error | '{0}' has no contract | Write a `contracts for` block, give the member a contract, or move the call to a `[NotVerified]` member. |
| `FV0039` | `ContractVisibilityViolation` | error | '{0}' is less visible than '{1}', whose contract mentions it | Expose the state through a public `pure` property or `ghost` member. |
| `FV0040` | `ContractTargetNotFound` | error | '{0}' does not exist in '{1}' | A member of a `contracts for` block must exist in the target type with the same signature. |
| `FV0049` | `NotSupportedInVerifiedCode` | error | {0} is not supported in verified code | The construct is outside of v1. Move it to a `[NotVerified]` member. See [Known limits](/Probatum/reference/limits/). |

## Solver

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0041` | `VerificationResourceExceeded` | error | The proof of '{0}' exceeded the resource limit of the solver | Not proved, never a success. Split the proof: `assert`, lemmas, `assert ... by`, `opaque`, smaller methods. |
| `FV0050` | `SolverNotAvailable` | error | The solver cannot be started: {0} | The solver is missing or is not Z3 5.5.0. Check `ProbatumSolverPath`, `PROBATUM_SOLVER` and the download. |
| `FV0051` | `NotCoveredByContract` | warning | No contract of '{0}' depends on '{1}' | Only with `VerifyContractsCoverage`. The contracts would still be proved with another value: complete them, test the value, or leave a detail that callers must not rely on. |

## Syntax

| Code | Name | Severity | Message | Hint |
| --- | --- | --- | --- | --- |
| `FV0042` | `OldNotAllowedHere` | error | 'old' is only allowed in a context with two states | Use `old` in `ensures`, in the body or in loop invariants, not in `requires`. |
| `FV0043` | `UnknownLabel` | error | There is no label '{0}' in scope | `old@L(e)` needs a C# label `L:` in scope. |
| `FV0044` | `ResultInVoidMethod` | error | 'result' cannot be used in a method that returns no value | A `void` method has no `result`. |
| `FV0045` | `ResultIsAmbiguous` | error | 'result' is ambiguous: a parameter has the same name | Rename the parameter or the local named `result`. |
| `FV0048` | `ContractKeywordShadowed` | warning | '{0}' refers to an existing member, not to the contract statement | A visible method named `assert`, `assume` or `reveal` takes precedence. Rename it if you meant the statement. |
| `CS9900` | `ContractSyntaxError` | error | Malformed contract: ... | A clause is malformed, for example `otherwise` without an exception type, or two `contracts for` contracts for one member. |

## By code

| Code | Name |
| --- | --- |
| `FV0001` | `PreconditionMightNotHold` |
| `FV0002` | `PostconditionMightNotHold` |
| `FV0003` | `ExceptionalPostconditionMightNotHold` |
| `FV0004` | `InheritedPostconditionMightNotHold` |
| `FV0005` | `OverridePreconditionTooStrong` |
| `FV0006` | `AssertionMightNotHold` |
| `FV0007` | `CalcStepMightNotHold` |
| `FV0008` | `InvariantMightNotHoldOnEntry` |
| `FV0009` | `InvariantMightNotBeMaintained` |
| `FV0010` | `CollectionModifiedDuringIteration` |
| `FV0011` | `InvariantMightNotHoldOnExit` |
| `FV0012` | `InvariantMightNotHoldAtCall` |
| `FV0013` | `OwnedObjectEscapes` |
| `FV0014` | `TerminationMightFail` |
| `FV0015` | `DecreasesStarNotAllowed` |
| `FV0016` | `ModifiesViolation` |
| `FV0017` | `ReadsViolation` |
| `FV0018` | `ImpureCallInContract` |
| `FV0019` | `WriteInPureMethod` |
| `FV0020` | `LambdaNotPure` |
| `FV0021` | `WriteInGhostContext` |
| `FV0022` | `GhostInCompiledCode` |
| `FV0023` | `QuantifierNotCompilable` |
| `FV0024` | `IndexOutOfRange` |
| `FV0025` | `KeyNotInMap` |
| `FV0026` | `EmptyRangeInMinMax` |
| `FV0027` | `DivisionByZero` |
| `FV0028` | `OverflowPossible` |
| `FV0029` | `NullDereference` |
| `FV0030` | `NullForgivingUnproven` |
| `FV0031` | `NonNullFieldNotInitialized` |
| `FV0032` | `NonNullArrayNotInitialized` |
| `FV0033` | `SubsetConstraintViolation` |
| `FV0034` | `SubsetTypeMayBeEmpty` |
| `FV0035` | `MatchNotExhaustive` |
| `FV0036` | `ClosedTypeExtended` |
| `FV0037` | `UndeclaredException` |
| `FV0038` | `MissingContract` |
| `FV0039` | `ContractVisibilityViolation` |
| `FV0040` | `ContractTargetNotFound` |
| `FV0041` | `VerificationResourceExceeded` |
| `FV0042` | `OldNotAllowedHere` |
| `FV0043` | `UnknownLabel` |
| `FV0044` | `ResultInVoidMethod` |
| `FV0045` | `ResultIsAmbiguous` |
| `FV0046` | `AssumeStatement` (warning) |
| `FV0047` | `NoTriggerFound` (warning) |
| `FV0048` | `ContractKeywordShadowed` (warning) |
| `FV0049` | `NotSupportedInVerifiedCode` |
| `FV0050` | `SolverNotAvailable` |
| `FV0051` | `NotCoveredByContract` (warning) |
| `CS9900` | `ContractSyntaxError` |
