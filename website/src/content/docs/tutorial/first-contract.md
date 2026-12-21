---
title: 1. A first contract
description: Create the project, give a static method a precondition and a postcondition, and see what the method and its callers must prove.
sidebar:
  order: 1
---

**Goal:** compute how many days a book is late, and let the compiler prove that the answer is right for every input.

## Create the project

```bash
dotnet new console -n Lending
cd Lending
```

Edit `Lending.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <VerifyContracts>true</VerifyContracts>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

`VerifyContracts` turns on the syntax of contracts and the proofs. See [Installation](/Probatum/start/installation/) if the package is not set up yet.

## Write the method

The library counts time in days since it opened: day 0, day 1, and so on. A loan has a due day; the book comes back on a return day. Create `Fees.cs`:

```csharp
namespace Lending;

public static class Fees
{
    public static int LateDays(int dueDay, int returnDay)
        requires dueDay >= 0 && returnDay >= 0
        ensures result >= 0
        ensures returnDay <= dueDay ==> result == 0
        ensures returnDay > dueDay ==> result == returnDay - dueDay
    {
        if (returnDay <= dueDay)
            return 0;
        return returnDay - dueDay;
    }
}
```

The clauses between the signature and the body are the **contract**:

- `requires` is the precondition. Every caller must prove it; the body can take it for granted.
- `ensures` is a postcondition. The body must make it true on every `return`. `result` is the returned value.
- `==>` is implication: "if the book is back on time, the result is 0".

Replace `Program.cs` with:

```csharp
namespace Lending;

[NotVerified]
public static class Program
{
    public static void Main()
    {
        Console.WriteLine($"Due on day 21, back on day 30: {Fees.LateDays(21, 30)} days late");
    }
}
```

`[NotVerified]` keeps `Main` out of the proofs: `Console.WriteLine` has no contract, and interpolated strings are not supported in verified code. Lesson 8 comes back to this boundary.

## Build and run

```bash
dotnet build
```

```
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

The build has proved the three postconditions for every pair of days allowed by the precondition. Run it:

```bash
dotnet run
```

```
Due on day 21, back on day 30: 9 days late
```

## Break the method

Swap the operands of the subtraction:

```csharp
        return dueDay - returnDay;
```

Build again:

```
Fees.cs(7,17): error FV0002: This postcondition might not hold when 'Lending.Fees.LateDays(int, int)' returns (possible counterexample: dueDay = 0, returnDay = 2147483647)
```

## Read the error

- `Fees.cs(7,17)` points at the clause that fails: line 7 is `ensures result >= 0`. A postcondition is reported on the clause, not on the `return`.
- `FV0002` is `PostconditionMightNotHold`. The [diagnostics reference](/Probatum/reference/diagnostics/) lists every code.
- `possible counterexample: dueDay = 0, returnDay = 2147483647` is an input that the solver could not rule out. Replay it: the book is late, so the method returns `0 - 2147483647`, which is negative.

Put `returnDay - dueDay` back, and the build succeeds again.

## Break a caller

A contract has two sides. The method proves its `ensures`; the caller proves the `requires`. Add `Notices.cs`:

```csharp
namespace Lending;

public static class Notices
{
    public static bool IsLate(int dueDay, int returnDay)
        ensures result == (returnDay > dueDay)
    {
        return Fees.LateDays(dueDay, returnDay) > 0;
    }
}
```

`Notices` is verified (it has no `[NotVerified]`), so the call must satisfy the precondition of `LateDays`:

```
Notices.cs(8,16): error FV0001: The precondition of 'Lending.Fees.LateDays(int, int)' might not hold here (possible counterexample: dueDay = -1, returnDay = 0)
```

`FV0001` is reported at the call. `IsLate` accepts any `int`, so nothing stops `dueDay` from being `-1`.

## Fix it

Pass the obligation on to the callers of `IsLate`:

```csharp
namespace Lending;

public static class Notices
{
    public static bool IsLate(int dueDay, int returnDay)
        requires dueDay >= 0 && returnDay >= 0
        ensures result == (returnDay > dueDay)
    {
        return Fees.LateDays(dueDay, returnDay) > 0;
    }
}
```

The build succeeds. Notice how `IsLate` was proved: the verifier never read the body of `LateDays`. It used its `ensures` clauses, which say that the result is positive exactly when `returnDay > dueDay`. Each method is proved on its own, against the contracts of the methods it calls.

## What you learned

- A contract is written between the signature and the body: `requires`, then `ensures`.
- A postcondition that fails is reported on the clause (`FV0002`); a precondition that fails is reported at the call (`FV0001`).
- A counterexample is a test case that the solver found for you.

More on contracts: [Method contracts](/Probatum/language/method-contracts/).

**Next:** [2. Arithmetic without overflow](/Probatum/tutorial/overflow/)
