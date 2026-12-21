---
title: MSBuild and compiler options
description: The MSBuild properties and items of the Probatum package, the environment variable of the solver, and the compiler feature flags.
sidebar:
  order: 2
---

## The package

```xml
<PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
```

Referencing the package replaces the C# compiler of the project, as `Microsoft.Net.Compilers.Toolset` does. The package is a development dependency: with `PrivateAssets="all"`, it does not flow to the projects that reference yours.

## Properties

| Property | Default | Meaning |
| --- | --- | --- |
| `VerifyContracts` | not set | `true` enables the syntax of contracts and proves them. Anything else leaves the contracts off: the package only replaces the compiler. |
| `VerifyContractsCoverage` | not set | `true` also reports the values that no contract describes, and writes a page that shows them. See [Coverage of the contracts](/Probatum/reference/coverage/). |
| `ProbatumSolverPath` | `$(PROBATUM_SOLVER)`, then the pinned copy | Path of the Z3 executable. When it is set (directly or through `PROBATUM_SOLVER`), nothing is downloaded. It must be Z3 5.5.0. |
| `ProbatumSolverDirectory` | `Probatum/z3/` in the local application data folder of the user | Where the pinned solver is installed, in a subfolder named after its version. End it with a slash. |
| `ProbatumSolverVersion` | `5.5.0` | The pinned version of Z3, set by the package. The compiler only accepts this version. |

The following are set by the package when `VerifyContracts` is `true`:

| Property | Value | Why |
| --- | --- | --- |
| `Features` | appends `contracts;verifyContracts;contractsSolverPath=$(ProbatumSolverPath)` | turns on the syntax and the proofs, and gives the solver to the compiler |
| `UseSharedCompilation` | `false` | the compiler server could keep an old compiler in memory after an update of the package |

With `VerifyContractsCoverage`, the package also appends `contractsCoverage=<folder>`, where the folder is `probatum-coverage` in the intermediate folder of the build (`obj/Debug/net10.0/`).

Your own `Features` are kept: the package appends to them.

## Items

When `VerifyContracts` is `true`, the package adds:

| Item | Value |
| --- | --- |
| `Reference` | `Probatum.Contracts`, from the package (`contracts/Probatum.Contracts.dll`) |
| `Using` | `Probatum.Contracts` |
| `Using` (static) | `Probatum.Contracts.ContractFunctions` |

`Probatum.Contracts` contains `[NotVerified]`, `[Fuel(n)]`, `Arrays.Create`, the mathematical types `seq`, `set`, `multiset` and `map`, the functions `fresh`, `unchanged` and `multiset`, and the prelude of contracts. It is built for .NET 10, so the project must target `net10.0` or later.

## Targets

| Target | When | What |
| --- | --- | --- |
| `ProbatumRestoreSolver` | before `CoreCompile`, when `VerifyContracts` is `true`, no path was given, and the solver is not installed yet | runs `dotnet run --file` on the script `tools/restore-solver.cs` of the package, which downloads Z3 5.5.0 from GitHub, checks its SHA-256 hash and installs it into `ProbatumSolverDirectory` |
| `ProbatumCoveragePage` | after `CoreCompile`, when `VerifyContractsCoverage` is `true` | runs `dotnet run --file` on the script `tools/coverage-report.cs` of the package, which writes the page of the [coverage](/Probatum/reference/coverage/). An error only gives a warning |

## Environment variable

| Variable | Meaning |
| --- | --- |
| `PROBATUM_SOLVER` | Path of the Z3 executable, used when `ProbatumSolverPath` is not set. |

## Example

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <VerifyContracts>true</VerifyContracts>
    <!-- Optional: keep the solver in the repository folder, for a CI cache -->
    <ProbatumSolverDirectory>$(MSBuildThisFileDirectory).z3/</ProbatumSolverDirectory>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## Compiler feature flags

The compiler reads these options from `-features:` on the command line, or from the MSBuild property `Features`.

| Flag | Meaning |
| --- | --- |
| `contracts` | Enables the syntax of contracts. |
| `verifyContracts` | Proves the contracts. Needs the syntax. |
| `contractsSolverPath=<path>` | Path of the solver. Without it, the compiler uses `PROBATUM_SOLVER`, then `z3` in the `PATH`. |
| `contractsDumpIvl=<folder>` | Writes the intermediate language of each verified member to the folder, one `.ivl` file per member. |
| `contractsDumpSmt=<folder>` | Writes the SMT-LIB query of each verified member to the folder, one `.smt2` file per member. |

The two dump flags are for diagnosing a proof. Set them in the project; the package appends its own flags to them:

```xml
<PropertyGroup>
  <Features>contractsDumpSmt=$(MSBuildProjectDirectory)/obj/smt</Features>
</PropertyGroup>
```

## LangVersion

`LangVersion=preview` also enables the syntax of contracts with this compiler, but it does not prove anything: only `verifyContracts` (set by `VerifyContracts`) does. Without `VerifyContracts`, `-features:contracts` and `LangVersion=preview`, the compiler behaves exactly like Roslyn.

The [datatypes](/Probatum/language/datatypes/) use the `closed` modifier of C# 15: on a `net10.0` project, they need `<LangVersion>preview</LangVersion>` (or `15`).

## Analyzers

The .NET analyzers run as usual. They see a statement of the specification language (`assert`, a loop `invariant`, a `ghost` local, and so on) as an opaque operation without children, since the specification is erased from the compiled program.
