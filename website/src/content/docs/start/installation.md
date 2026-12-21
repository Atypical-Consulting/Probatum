---
title: Installation
description: Add the Probatum package to a project, enable the proofs, and manage the Z3 solver locally and in CI.
sidebar:
  order: 2
---

Probatum ships as one NuGet package, `Probatum`. It replaces the C# compiler of the project, adds the assembly `Probatum.Contracts` (attributes, mathematical types, prelude of contracts) and installs the solver on the first build.

The package is on [nuget.org](https://www.nuget.org/packages/Probatum).

## Requirements

- The .NET 10 SDK or later. The first build runs a small C# script with `dotnet run --file` to install the solver.
- A project that targets `net10.0` or later: the package references `Probatum.Contracts`, which is built for .NET 10.
- On the first build, access to `github.com`, where the solver is downloaded from (see [Offline builds](#offline-builds) otherwise).

## Add the package

Reference the package and set `VerifyContracts`:

```xml
<ItemGroup>
  <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
</ItemGroup>
<PropertyGroup>
  <VerifyContracts>true</VerifyContracts>
</PropertyGroup>
```

`PrivateAssets="all"` keeps the package to this project: the projects and packages that reference yours get your assembly, not the compiler.

`VerifyContracts` does three things:

- it enables the syntax of contracts (`-features:contracts`) and the proofs;
- it references `Probatum.Contracts` and adds two global usings: `Probatum.Contracts` and `static Probatum.Contracts.ContractFunctions` (which provides `fresh`, `unchanged` and `multiset`);
- it turns off the compiler server (`UseSharedCompilation=false`), which could keep an old compiler in memory after an update of the package.

Without `VerifyContracts`, the package only replaces the compiler, and the contracts are not enabled. The [MSBuild reference](/Probatum/reference/msbuild/) describes every property.

The examples in this documentation assume `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>`, as in a new .NET project.

## The solver

The proofs depend on the exact version of the solver, so Probatum pins one: **Z3 5.5.0**. On the first build, the target `ProbatumRestoreSolver` downloads it from the Z3 releases on GitHub, checks its SHA-256 hash against the value pinned in the package, and extracts it into the cache of the user. The build says so:

```
Probatum: installing Z3 5.5.0 into /Users/you/Library/Application Support/Probatum/z3/
```

The default directory is `Probatum/z3/` under the local application data folder of the user:

| System | Default location of the solver |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Probatum\z3\5.5.0\z3.exe` |
| macOS | `~/Library/Application Support/Probatum/z3/5.5.0/z3` |
| Linux | `~/.local/share/Probatum/z3/5.5.0/z3` |

The pinned builds exist for Windows, macOS and Linux, on x64 and arm64. Later builds reuse the installed copy.

### Use another copy of the solver

The compiler looks for the solver in this order:

1. the MSBuild property `ProbatumSolverPath`;
2. the environment variable `PROBATUM_SOLVER`;
3. the pinned copy in `ProbatumSolverDirectory`, downloaded if it is missing.

When you give a path with `ProbatumSolverPath` or `PROBATUM_SOLVER`, nothing is downloaded. The executable must still be Z3 5.5.0: the compiler checks the version and refuses any other with error `FV0050` (`SolverNotAvailable`).

```xml
<PropertyGroup>
  <ProbatumSolverPath>/opt/z3-5.5.0/bin/z3</ProbatumSolverPath>
</PropertyGroup>
```

To keep the downloaded copy elsewhere, set `ProbatumSolverDirectory`. End the path with a slash: the version folder is appended to it as is.

```xml
<PropertyGroup>
  <ProbatumSolverDirectory>$(MSBuildThisFileDirectory).tools/z3/</ProbatumSolverDirectory>
</PropertyGroup>
```

### Offline builds

A build without network access needs the solver to be there already. Either:

- run one build with network access, then build offline with the same `ProbatumSolverDirectory`; or
- install Z3 5.5.0 yourself and point `ProbatumSolverPath` or `PROBATUM_SOLVER` to it.

The NuGet packages themselves must also be available offline, as for any .NET build.

## Continuous integration

- **Cache the solver.** Put it in a directory of the workspace with `ProbatumSolverDirectory`, and cache that directory with a key that contains the version `5.5.0` and the operating system. A cache hit skips the download.
- **Expect the same results everywhere.** The solver runs with a fixed random seed and a resource limit counted in solver steps, not in seconds. A proof that passes on your machine passes on the build server, whatever its speed.
- **Treat every `FV` error as a failure.** The errors of the verifier cannot be suppressed with `NoWarn` or `#pragma`. The warnings (`FV0046` to `FV0048`) can, and `TreatWarningsAsErrors` applies to them as to any warning.

An example for GitHub Actions, on Linux or macOS runners:

```yaml
- uses: actions/cache@v6
  with:
    path: .z3
    key: z3-5.5.0-${{ runner.os }}-${{ runner.arch }}
- run: dotnet build -p:ProbatumSolverDirectory=${{ github.workspace }}/.z3/
```

## The dotnet CLI and Visual Studio

The package lays out the compiler like `Microsoft.Net.Compilers.Toolset`: it replaces the compiler of the .NET SDK and the one of Visual Studio, for the builds of the projects that reference it. The **dotnet CLI** (`dotnet build`, `dotnet run`, `dotnet test`) is the tested path.

Builds from Visual Studio or MSBuild for .NET Framework use the same layout but have not been tested. The build is the reference.

## Editors

The editors use their own copy of Roslyn for IntelliSense, which does not know the syntax of contracts: it reports errors on code that builds. The releases after 1.2.0 contain the language server of Roslyn with the compiler of Probatum, as `probatum-language-server-<rid>.zip`. It understands the contracts, and shows the failed proofs with their counterexamples. It needs the .NET 10 runtime.

- **Zed**: the extension [CSharp Probatum](https://github.com/Atypical-Consulting/zed-probatum) runs this server in the projects that ask for it.
- **Other editors that let you choose the language server**: run `Microsoft.CodeAnalysis.LanguageServer --stdio --autoLoadProjects`. Only Zed has been tested.
- **Visual Studio and Rider**: they cannot use another language server for C#.

## Check the installation

Create a project, add the package and `VerifyContracts`, and put this in a file:

```csharp
namespace Docs;

public static class Check
{
    public static int Twice(int x)
        requires -1000 <= x && x <= 1000
        ensures result == 2 * x
        => x + x;
}
```

`dotnet build` succeeds. Change `x + x` to `x + 1` and build again: the build fails with `FV0002`, a postcondition that might not hold, and a counterexample. Then follow [Your first proof](/Probatum/start/first-proof/).
