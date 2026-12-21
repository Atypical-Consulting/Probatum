![Probatum banner](banner.png)

<h1 align="center">Probatum</h1>

<p align="center"><strong>C# with contracts that the compiler proves.</strong></p>

<p align="center">
  <a href="https://www.nuget.org/packages/Probatum"><img alt="NuGet" src="https://img.shields.io/nuget/v/Probatum?label=NuGet"></a>
  <a href="https://github.com/Atypical-Consulting/Probatum/actions/workflows/contracts.yml"><img alt="CI" src="https://github.com/Atypical-Consulting/Probatum/actions/workflows/contracts.yml/badge.svg?branch=features%2Fcontracts"></a>
  <a href="https://atypical-consulting.github.io/Probatum/"><img alt="Documentation" src="https://img.shields.io/badge/docs-site-2b5cf6"></a>
  <a href="../License.txt"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-blue"></a>
</p>

<p align="center">
  <a href="#example">Example</a> &bull;
  <a href="#quick-start">Quick start</a> &bull;
  <a href="#what-is-proved">What is proved</a> &bull;
  <a href="#how-it-works">How it works</a> &bull;
  <a href="#development">Development</a>
</p>

Probatum is a fork of [Roslyn](https://github.com/dotnet/roslyn) that adds formal specifications to C#: preconditions, postconditions,
invariants, ghost code, lemmas. A solver proves them during the compilation, as [Dafny](https://dafny.org) does, in a syntax that is
still C#. What cannot be proved is a compilation error, with a counterexample when the solver finds one.

> [!IMPORTANT]
> Probatum is experimental, and it is not a Microsoft product. The [documentation](https://atypical-consulting.github.io/Probatum/)
> describes the language of the contracts and its limits.

## Example

```csharp
public sealed class Account
{
    private int _balance;

    invariant 0 <= _balance && _balance <= Limit;

    public pure int Balance => _balance;

    public bool TryWithdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures result == (old(Balance) >= amount)
        ensures Balance == (result ? old(Balance) - amount : old(Balance))
    {
        if (amount > _balance)
            return false;

        _balance -= amount;
        return true;
    }
}
```

Remove the test of the balance, and the project does not compile any more:

```
Account.cs(28,17): error FV0011: The invariant of 'Bank.Account' might not hold on exit (possible counterexample: amount = 1000001)
```

The complete project is in [`samples/Bank`](../samples/Bank).

## Quick start

Reference the package, and set `VerifyContracts`:

```xml
<ItemGroup>
  <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
</ItemGroup>
<PropertyGroup>
  <VerifyContracts>true</VerifyContracts>
</PropertyGroup>
```

The package replaces the compiler of the SDK, like `Microsoft.Net.Compilers.Toolset`. The first build downloads the pinned version of
Z3 into the cache of the user and checks its hash; `ProbatumSolverPath` or the environment variable `PROBATUM_SOLVER` gives another copy.

`[NotVerified]` excludes a type or a member, so that an existing project can adopt the contracts step by step.

## What is proved

- The contracts of every member, at each call and at each return, inherited contracts included.
- The absence of null dereferences, indexes out of range, divisions by zero, overflows and undeclared exceptions.
- The termination of the loops and of the recursive members.
- What a member can change (`modifies`) and read (`reads`), including behind aliases.

The contracts disappear from the compiled code, except for the preconditions with `otherwise`, which become tests for the callers that are
not verified. They travel with the assembly, so that another verified project can use them.

A proof relies on what the source asks to trust: `assume`, `[NotVerified]` members and the `contracts for` blocks that describe a library.
A solver that gives up is always an error. The [specification](../docs/contracts/SPEC.md) lists the constructs that are not supported yet.

## How it works

```
C# source ─► lexer, parser and binder of Roslyn, extended ─► bound tree
          ─► intermediate language ─► verification conditions ─► SMT-LIB ─► Z3
          ─► diagnostics and counterexamples ─► emit, without the ghost code
```

Without `<VerifyContracts>`, `-features:contracts` or `LangVersion=preview`, the compiler behaves exactly like Roslyn.

| Folder | Content |
| --- | --- |
| [`docs/contracts`](../docs/contracts) | specification of the language, architecture and decisions (in French) |
| [`src/Compilers/CSharp/Portable/Verification`](../src/Compilers/CSharp/Portable/Verification) | translation of C# to the intermediate language |
| [`src/Verifier`](../src/Verifier) | intermediate language, verification conditions, solver, prelude |
| [`src/Verifier/Tests`](../src/Verifier/Tests) | acceptance and soundness suites, unit tests |

## Development

You need the .NET SDK of [`global.json`](../global.json) and the .NET 10 runtime.

```bash
dotnet run --file src/Verifier/restore-solver.cs          # downloads the pinned version of Z3
dotnet build src/Compilers/CSharp/csc/AnyCpu -f net10.0   # the compiler
dotnet run --project samples/Bank                         # proves the sample, then runs it
dotnet build samples/Bank -p:Bug=true                     # refuses the wrong implementation
dotnet test src/Verifier/Tests/Unit
dotnet test src/Verifier/Tests/Harness
dotnet test src/Compilers/CSharp/Test/Syntax -f net10.0
```

Read the [contributing guide](CONTRIBUTING.md) and the [handoff](../docs/contracts/HANDOFF.md) before a change: soundness comes first, the specification decides, and the differences with
Roslyn stay small. For the rest of the compiler, see the [documentation of Roslyn](../README.md).

## License

[MIT](../License.txt), like Roslyn. Z3 is downloaded from its own repository and has its own MIT license.
