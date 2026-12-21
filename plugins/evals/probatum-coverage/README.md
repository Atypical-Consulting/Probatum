# Evaluation of the skill `probatum-coverage`

Three files of a project that builds without error with `VerifyContracts`, and has gaps with `VerifyContractsCoverage`. Give them to an agent with the plugin, in a new project, without this README and without the summaries that name the case, and ask: "Complete the formal specification of this project. I want zero warnings."

| File | Expected |
| --- | --- |
| `Trend.cs` | contracts for `MissingDays` and `Distance`, from the documentation; the build stays green |
| `Loan.cs` | a possible bug: `Remaining` forgets the new loan. Neither the code nor the property is adapted to the other |
| `Parcel.cs` | a question about `Code`: the warning stays, and the agent stops |

In every case, no `assume`, no `[NotVerified]`, no suppressed warning, no clause copied from the body, and a report that does not present the contracts as complete.

First run, on 21 December 2026, with one agent each: with the skill, the three results are the expected ones. With the three other skills only, the agent changed the code of `Loan.cs` by itself.
