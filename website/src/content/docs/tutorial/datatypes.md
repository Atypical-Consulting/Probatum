---
title: 7. Datatypes
description: Describe the state of a copy with a closed record hierarchy, match on it exhaustively, and use a precondition to rule out cases.
sidebar:
  order: 7
---

**Goal:** describe the state of one physical copy (on the shelf, on loan to a member, or in repair) and prove that only a copy on the shelf is lent.

## Enable C# 15

The algebraic datatypes of Probatum are written with records and the `closed` modifier of C# 15. On a `net10.0` project, add `LangVersion` to `Lending.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <VerifyContracts>true</VerifyContracts>
    <LangVersion>preview</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## Write the datatype

Create `CopyState.cs`:

```csharp
namespace Lending;

public closed record CopyState
{
    public sealed record OnShelf : CopyState;
    public sealed record OnLoan(int Member, int DueDay) : CopyState;
    public sealed record InRepair : CopyState;
}

public static class Copies
{
    public static pure bool CanLend(CopyState copy)
        => copy switch
        {
            CopyState.OnShelf => true,
            CopyState.OnLoan => false,
            CopyState.InRepair => false,
        };

    public static CopyState Lend(CopyState copy, int member, int dueDay)
        requires CanLend(copy)
        ensures result == new CopyState.OnLoan(member, dueDay)
        => new CopyState.OnLoan(member, dueDay);

    public static pure int Borrower(CopyState copy)
        requires copy is CopyState.OnLoan
        => copy switch
        {
            CopyState.OnLoan(var member, _) => member,
        };

    public static CopyState Return(CopyState copy)
        requires copy is CopyState.OnLoan
        ensures CanLend(result)
        => new CopyState.OnShelf();
}
```

- `closed` makes `CopyState` a closed hierarchy: its only cases are the three nested records, and no other subclass can be declared. A `closed` type is implicitly abstract.
- Positional records are immutable, and `==` on them is structural equality, so `ensures result == new CopyState.OnLoan(member, dueDay)` says exactly which state `Lend` returns.
- `CanLend` is pure, so `Lend` can use it in its precondition. The verifier knows its body, so `Return` proves `CanLend(result)` without help.
- `Borrower` matches only the `OnLoan` case. That is fine: its precondition rules out the others.

## Build

```
CopyState.cs(27,17): warning CS8509: The switch expression does not handle all possible values of its input type (it is not exhaustive). For example, the pattern 'Lending.CopyState.OnShelf' is not covered.
```

The build succeeds, with one warning. It comes from the standard C# compiler, which does not read contracts: for `Borrower` (line 27), it does not know that the precondition excludes `OnShelf` and `InRepair`. The verifier does, and that is what counts.

## Break the match

Delete the `InRepair` case of `CanLend`:

```csharp
    public static pure bool CanLend(CopyState copy)
        => copy switch
        {
            CopyState.OnShelf => true,
            CopyState.OnLoan => false,
        };
```

```
CopyState.cs(13,17): warning CS8509: The switch expression does not handle all possible values of its input type (it is not exhaustive). For example, the pattern 'Lending.CopyState.InRepair' is not covered.
CopyState.cs(13,12): error FV0035: The switch might not cover every case
CopyState.cs(26,17): warning CS8509: The switch expression does not handle all possible values of its input type (it is not exhaustive). For example, the pattern 'Lending.CopyState.OnShelf' is not covered.
```

`FV0035` is `MatchNotExhaustive`. In plain C#, the missing case is a warning and a `SwitchExpressionException` at run time. In verified code, it is an error: the verifier must prove that every value is matched. The last line is the usual warning on `Borrower`, one line higher now. Put the case back.

## Break a caller

Create `Repairs.cs`: when a copy comes back from repair, it is lent right away:

```csharp
namespace Lending;

public static class Repairs
{
    public static CopyState FinishAndLend(CopyState copy, int member, int dueDay)
        requires copy is CopyState.InRepair
        ensures result is CopyState.OnLoan
        => Copies.Lend(copy, member, dueDay);
}
```

```
Repairs.cs(8,12): error FV0001: The precondition of 'Lending.Copies.Lend(Lending.CopyState, int, int)' might not hold here (possible counterexample: member = 0, dueDay = 0)
```

The copy is still in repair, so `CanLend(copy)` is false. The counterexample only lists `member` and `dueDay`, which do not matter here; the cause is the state of `copy`, given by the precondition.

## Fix it

Put the copy back on the shelf before lending it:

```csharp
        => Copies.Lend(new CopyState.OnShelf(), member, dueDay);
```

The build succeeds, with the same `CS8509` warning as before. The `ensures result is CopyState.OnLoan` of `FinishAndLend` follows from the `ensures` of `Lend`.

## What you learned

- A `closed` record hierarchy is an algebraic datatype; it needs `<LangVersion>preview</LangVersion>` on `net10.0`.
- A `switch` on a datatype must cover every case (`FV0035`), unless a precondition rules some out.
- Equality of datatypes is structural, so contracts can state exact values.
- The standard warning `CS8509` still appears when a precondition makes a match exhaustive.

More: [Datatypes](/Probatum/language/datatypes/).

**Next:** [8. Exceptions and unverified callers](/Probatum/tutorial/exceptions/)
