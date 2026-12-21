# Probatum plugin for Claude Code

Skills that help coding agents work with [Probatum](https://atypical-consulting.github.io/Probatum/), the C# compiler that proves contracts at build time.

| Skill | Use it to |
| --- | --- |
| `probatum-setup` | add the `Probatum` package to a .NET project, manage the Z3 solver, cache it in CI, adopt verification gradually |
| `probatum-contracts` | write `requires`, `ensures`, `modifies`, invariants, ghost code, lemmas, datatypes and `contracts for` blocks |
| `probatum-fix-proof` | read an `FVxxxx` error and its counterexample and fix the proof without weakening it |
| `probatum-coverage` | find the values that no contract describes, and complete the contracts from the intention instead of the code |

## Install

In Claude Code:

```
/plugin marketplace add Atypical-Consulting/Probatum
/plugin install probatum@probatum
```

The skills load on demand when a task matches their description.

## Requirements of the projects

.NET 10 SDK, a project that targets `net10.0` or later, and the `Probatum` NuGet package (`1.*`). See [Installation](https://atypical-consulting.github.io/Probatum/start/installation/).
