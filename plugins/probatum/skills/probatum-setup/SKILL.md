---
name: probatum-setup
description: Add the Probatum verifying C# compiler to a .NET project and run it locally and in CI. Use when the user wants to install, set up, enable or try Probatum, add the Probatum NuGet package, turn on VerifyContracts, adopt formal verification gradually in an existing C# codebase with [NotVerified], configure or cache the Z3 solver (ProbatumSolverPath, PROBATUM_SOLVER, ProbatumSolverDirectory, offline builds), set up GitHub Actions for a Probatum project, or when a build fails with FV0050 (solver not available).
---

# Setting up Probatum

Probatum is one NuGet package, `Probatum`. It replaces the C# compiler of the project (like `Microsoft.Net.Compilers.Toolset`), adds the `Probatum.Contracts` assembly, and installs the pinned Z3 solver on the first build. Failed proofs become `FVxxxx` build errors.

## Requirements

- .NET 10 SDK or later (the first build runs `dotnet run --file` to fetch the solver).
- The project targets `net10.0` or later (`Probatum.Contracts` is built for .NET 10).
- On the first build, network access to `github.com` (solver download), unless a solver path is given.

## Add it to a project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <VerifyContracts>true</VerifyContracts>
    <!-- only if the code uses closed record datatypes (C# 15 'closed') -->
    <LangVersion>preview</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

- `PrivateAssets="all"`: the compiler does not flow to projects that reference this one; they get the assembly and its contracts.
- `VerifyContracts=true` enables the contract syntax and the proofs, references `Probatum.Contracts`, adds the global usings `Probatum.Contracts` and `static Probatum.Contracts.ContractFunctions` (`fresh`, `unchanged`, `multiset`), and sets `UseSharedCompilation=false`. Do not add these by hand.
- Without `VerifyContracts`, the package only swaps the compiler and behaves exactly like Roslyn.
- `LangVersion=preview` alone enables the syntax but proves nothing. It is only required for `closed` datatypes.
- Keep `Nullable=enable`: non-nullable types then become proved guarantees.
- If restore cannot find `Probatum` on the configured feeds, ask the user where the package comes from (a local folder of `.nupkg` files goes in `nuget.config` as a `packageSources` entry). Do not substitute another package.

Use the **dotnet CLI** (`dotnet build`, `dotnet test`, `dotnet run`): it is the tested path. Visual Studio and .NET Framework MSBuild builds are untested. IDEs use their own Roslyn for IntelliSense and may underline contract syntax; the build output is the reference.

## Check the installation

Add this file and run `dotnet build`:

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

The build succeeds. Changing `x + x` to `x + 1` must fail with `error FV0002` and a counterexample. If it does not fail, verification is not on: check `VerifyContracts` and that the package restored.

## The solver

Probatum pins **Z3 5.5.0**. The target `ProbatumRestoreSolver` downloads it on the first build, checks its SHA-256 and installs it into the user cache. The build prints `Probatum: installing Z3 5.5.0 into ...`.

| System | Default location |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Probatum\z3\5.5.0\z3.exe` |
| macOS | `~/Library/Application Support/Probatum/z3/5.5.0/z3` |
| Linux | `~/.local/share/Probatum/z3/5.5.0/z3` |

Lookup order:

1. MSBuild property `ProbatumSolverPath`;
2. environment variable `PROBATUM_SOLVER`;
3. the pinned copy in `ProbatumSolverDirectory` (downloaded if missing).

With 1 or 2 nothing is downloaded, but the executable must still be Z3 5.5.0, or the build fails with `FV0050` (`SolverNotAvailable`, "The solver cannot be started: ..."). `ProbatumSolverDirectory` must end with a slash; the version folder is appended.

Offline builds: build once online with the same `ProbatumSolverDirectory`, or install Z3 5.5.0 and set `ProbatumSolverPath`/`PROBATUM_SOLVER`. NuGet packages must also be available offline.

For `FV0050`: check the path, that `z3 --version` reports 5.5.0, and network access for the first download.

## Continuous integration

Results are deterministic (fixed seed, resource limit counted in solver steps, not seconds): a proof that passes locally passes in CI. Cache the solver inside the workspace:

```yaml
- uses: actions/checkout@v6
- uses: actions/setup-dotnet@v5
  with:
    dotnet-version: 10.0.x
- uses: actions/cache@v6
  with:
    path: .z3
    key: z3-5.5.0-${{ runner.os }}-${{ runner.arch }}
- run: dotnet build -p:ProbatumSolverDirectory=${{ github.workspace }}/.z3/
```

- Every `FV` error fails the build and cannot be suppressed (`NoWarn`, `#pragma`, `.editorconfig` do not apply). Only the warnings `FV0046` (assume), `FV0047` (no trigger) and `FV0048` (keyword shadowed) can be; `TreatWarningsAsErrors` applies to them.
- The pinned builds exist for Windows, macOS and Linux on x64 and arm64.

## Gradual adoption in an existing project

Adopt by choosing the **scope** of verification, never by weakening proofs.

1. **Swap the compiler only.** Add the package without `VerifyContracts`; build and run the tests. Behaviour is identical to Roslyn. (A project already on `LangVersion=preview` may see `FV0048` where a method named `assert`, `assume` or `reveal` is called.)
2. **Turn proofs on, everything excluded.** Set `VerifyContracts=true` and put `[NotVerified]` on every type (or member) until the build is clean. Expect `FV0038` (BCL calls without contracts) and `FV0049` (unsupported constructs) otherwise.

   ```csharp
   [NotVerified]
   public static class ReportExporter
   {
       // I/O, LINQ, string formatting: not verified for now
   }
   ```

3. **Verify one type at a time.** Remove `[NotVerified]` from one type, build, fix, repeat. Start with pure logic with few dependencies (calculations, parsers, state machines, value objects) or where correctness matters most (money, limits, indexes). For each type: fix overflow, null and index errors first; add `requires` the code relies on (with `otherwise` on public members); add `ensures` callers need and class invariants; mark properties used in contracts `pure`. Use the `probatum-contracts` and `probatum-fix-proof` skills.
4. **Dependencies.** For calls without contracts: move them to `[NotVerified]` members at the edges (I/O, logging), write minimal `contracts for` blocks, or give your own `[NotVerified]` members a contract. Libraries built with Probatum carry their contracts in their assembly.
5. **Track what is trusted:** every `assume` (warning `FV0046`), every `[NotVerified]` member's contract, every `contracts for` block, referenced assemblies' contracts, and the toolchain (Z3 5.5.0). This set should shrink over time.

`[NotVerified]` removes code from the proof, not from the program; its contract (if any) is assumed by callers without proof. Never add it to hide a failing proof unless the user asks.

## Debug flags

```xml
<PropertyGroup>
  <Features>contractsDumpIvl=$(MSBuildProjectDirectory)/obj/ivl;contractsDumpSmt=$(MSBuildProjectDirectory)/obj/smt</Features>
</PropertyGroup>
```

Writes one `.ivl` and one `.smt2` per verified member. The package appends its own flags to `Features`, so project values are kept.

## Reference

- Docs: https://atypical-consulting.github.io/Probatum/ (start/installation, reference/msbuild, guides/adopting).
- Properties: `VerifyContracts`, `ProbatumSolverPath`, `ProbatumSolverDirectory`, `ProbatumSolverVersion` (5.5.0, set by the package). Environment: `PROBATUM_SOLVER`.
