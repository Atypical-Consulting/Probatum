---
name: probatum-coverage
description: Find what Probatum contracts leave out and complete them - build with VerifyContractsCoverage, read the FV0051 warnings (NotCoveredByContract, "No contract of ... depends on ..."), and close each gap with a contract that comes from the intention, a test, or a question. Use after writing the formal specification of a class, file or project, when the user asks what is missing in the contracts, whether the contracts are complete or cover all the code, for the coverage of the proofs, or when a build reports FV0051.
---

# Completing Probatum contracts

A green build says that the code respects its contracts, not that the contracts describe the code. `ensures result is Signal.NotReady <==> day < 10` is proved whatever `NotReady` contains. The coverage of the contracts gives the values that no contract describes. It finds gaps; only an intention can fill them.

## Non-negotiable rule

The goal is a specification that says what the code **should** do, never zero warnings. Do **not**, even when the user asks for zero warnings:

- **copy the body into an `ensures`.** `ensures result == price - top`, read from `=> price - top`, is proved whatever the code does: a bug becomes the specification;
- **change or delete code** to remove a warning;
- **hide the gap** with `[NotVerified]`, `assume`, `NoWarn`, `#pragma` or `.editorconfig`;
- **adapt a property to the code** when its proof fails. A property that comes from the documentation and cannot be proved may be a bug: it is a result, so report it;
- **invent an intention.** If nothing says what a value should be, ask.

If a clean list is the request, say why some warnings stay.

## Workflow

1. **Start from a green build.** Members with a failed proof are not analyzed: use `probatum-fix-proof` first.
2. **Measure:**

   ```bash
   dotnet build --no-incremental -p:VerifyContractsCoverage=true 2>&1 | grep -E "error|FV0051|Probatum: coverage" | sort -u
   ls obj/*/*/probatum-coverage/*.json
   ```

   The JSON files, one for each member, prove that the measure ran. Without them, the installed version of the package has no coverage, which needs 1.5.0 or later: say so, propose the update, and do not present the absence of warnings as a result.
3. **Look for the intention of each value**, outside of the body: XML documentation, names, specifications and README, tests, what the callers do with the value.
4. **Give each warning exactly one answer:**

   | Answer | When |
   | --- | --- |
   | a contract | a source other than the body says what the value should be |
   | a test | values are known, but the property cannot be said more simply than the code |
   | left as it is | a detail that the callers must not rely on |
   | a question | the intention is not written anywhere, or two sources disagree |

5. **Prove** what you have added. When a proof fails, decide with `probatum-fix-proof` if it only needs help. If the counterexample shows that the code contradicts the documentation, **stop on this member**: remove your clause so that the build stays green, change neither the code nor the property, and report both with the counterexample.
6. **Measure again**, and go back to step 3 for the new warnings. Stop when each remaining warning has an answer, or after a round that has closed none.

## From the intention, not from the body

```csharp
/// <summary>Not enough data yet.</summary>
/// <param name="MissingDays">The number of days to wait before the first signal, on day 10.</param>
public sealed record NotReady(int MissingDays) : Signal;
```

```csharp
// Copied: the body says "10 - day", so the clause does too. It would also have accepted a wrong body.
ensures result is Signal.NotReady(var d) ==> d == 10 - day

// From the documentation: waiting MissingDays days leads to day 10, and there is something to wait for.
ensures result is Signal.NotReady(var missing) ==> missing > 0 && day + missing == 10
```

The two clauses can be equivalent. What matters is that the second one was written before a look at the body, so a wrong body fails. When the body is really the clearest definition, propose it to the user as such instead of adding it.

Prefer, in this order: a relation that the documentation states, a bound with a meaning (`0 <= percent && percent <= 100`), what the value lets a caller do. A bound that is only there to touch the value, like `ensures result >= int.MinValue`, is a copy with less information.

## Reading the messages

- `No contract of 'M' depends on 'e'`: the postconditions of `M` are proved without knowing the value of `e`. A value that only takes part in an overflow or an index check is reported too.
- `The solver could not find what the contracts of 'M' depend on`: `M` is proved, but nothing is known of its coverage. It is not a gap and there is nothing to repair. Review `M` by hand and list it in the report.
- No message is not a proof of completeness: `ensures result > 0` depends on the result without describing it. Members without `ensures` give no warning: their JSON file has the state `noContract`. The versions after 1.5.0 also write a page, `index.html`, for the developer: it lists them, as well as what the proofs trust.

## Report to the user

1. The contracts added, each with **the source of its intention** (file and line, or the sentence).
2. The possible bugs: what the documentation says, what the code does, the counterexample.
3. The questions.
4. The warnings left, with their reason, and the members without an answer of the solver.
5. One sentence: the absence of a warning does not mean that the specification is complete.
