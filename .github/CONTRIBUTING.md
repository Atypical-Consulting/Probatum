# Contributing to Probatum

This guide is about the contracts and the verifier. For a problem that the original compiler also has, see the
[guide of Roslyn](../CONTRIBUTING.md).

## Before you start

- Report a bug with the smallest program that shows it. A wrong program that is accepted comes before everything else.
- Open an issue before a change of the language: the [specification](../docs/contracts/SPEC.md) decides, and it changes first.
- Read the [handoff](../docs/contracts/HANDOFF.md): it gives the architecture, the encoding and the decisions (in French).

## Set up

You need the .NET SDK of [`global.json`](../global.json) and the .NET 10 runtime.

```bash
dotnet run --file src/Verifier/restore-solver.cs   # the pinned version of Z3
dotnet test src/Verifier/Tests/Unit
dotnet test src/Verifier/Tests/Harness
dotnet test src/Compilers/CSharp/Test/Syntax -f net10.0
```

| You want to | Command |
| --- | --- |
| check one acceptance case | `dotnet run --project src/Verifier/Tests/Harness -- --report --only 04` |
| see the steps of a proof | add `--dump-ivl <folder> --dump-smt <folder>` |
| accept new snapshots | run the harness with `PROBATUM_UPDATE_SNAPSHOTS=1`, then read the difference |
| fuzz for longer | run the harness with `PROBATUM_FUZZING=250` (programs for each case) |
| regenerate the syntax | `dotnet run --file eng/generate-compiler-code.cs` |

## Rules

1. **Soundness first.** Never weaken a check, and never read an answer `unknown` of the solver as a success.
2. **Expectations do not move.** Discuss a `//!` marker that seems wrong, do not edit it.
3. **Small differences with Roslyn.** New code goes in new files. List each file of Roslyn that you change in the handoff, section 3.
4. **Everything behind the flag.** Without the contracts, the compiler behaves like Roslyn.
5. **Same input, same output.** No unordered collection in the generation, and no limit that depends on the time.

## Pull requests

Use [Conventional Commits](https://www.conventionalcommits.org), one subject for each commit, in English: the title of the pull request
becomes the commit. The CI runs the verifier on three operating systems, and the suites of the compiler.

By taking part, you agree to follow the [code of conduct](CODE_OF_CONDUCT.md).
