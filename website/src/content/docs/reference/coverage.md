---
title: Coverage of the contracts
description: How to find the values of the code that no contract describes, what the warning FV0051 means, and what its absence does not mean.
sidebar:
  order: 6
---

A build without errors says that the code respects its contracts. It does not say that the contracts describe the code: a method without `ensures` is always proved.

## Use it

```bash
dotnet build -p:VerifyContractsCoverage=true
```

The build gives warnings, and the path of a page that shows the same information in the sources:

```
Probatum: coverage of the contracts: /home/me/app/obj/Debug/net10.0/probatum-coverage/index.html
```

A project that is up to date is not compiled again, so a second build does not repeat the warnings. The page stays. Add `--no-incremental` to see the warnings again.

```csharp
public closed record Signal
{
    public sealed record NotReady(int MissingDays) : Signal;
    public sealed record Ready : Signal;
}

public static pure Signal At(int day)
    requires 0 <= day
    ensures result is Signal.NotReady <==> day < 10
    => day < 10 ? new Signal.NotReady(10 - day) : new Signal.Ready();
```

```
warning FV0051: No contract of 'Indicator.At(int)' depends on '10 - day'
```

The contract says when the result is `NotReady`, but not what `MissingDays` contains. `new Signal.NotReady(0)` would be proved too.

## The page

The versions after 1.5.0 write it. One HTML file, without script and without network access: open it from the disk, or keep it as an artifact of your CI. See [the page of the sample Bank](/Probatum/coverage-bank.html).

- **Values that no contract describes**: the members that have the most of them come first, with a link to each line.
- **What the proofs rely on**: the `[NotVerified]` members, the `assume` statements and the `contracts for` blocks. A proof is worth what it relies on.
- **Definitions to read**: the pure functions without `ensures`. Nothing says what they should be, so only a reader or a test can check them.
- **Other members that are not analyzed**, with the reason.
- **Sources**: the values are marked where they are. Each line has its own address, to share it in a review.

The page gives counts and no percentage: a high one would look like a guarantee. It is written when the build succeeds.

## What is reported

The compiler follows the values that the code assigns or returns, and the components of the datatypes and of the tuples. A value is reported when the proofs of the contracts (`ensures`, `throws ... ensures`, class invariants) do not need it, even through an `assert` or a loop invariant.

A value that only takes part in a check of the code, such as an overflow or an index, is reported too: the contracts would hold with any other value that passes this check.

These members are not analyzed: ghost code, members without postcondition, and members with a failed proof.

## What to do with a warning

- **Complete the contract**, when callers rely on the value. Write what it should be, from the intention. A copy of the code, such as `ensures result == <the body>`, turns a bug into a specification.
- **Test it**, when the property cannot be said more simply than the code.
- **Leave it**, when it is a detail that callers must not rely on.

## What it does not say

**No warning does not mean that the contracts are complete.** `ensures result > 0` depends on the result without describing all of it, and no tool can report a property that nobody has thought of.

The report comes from a second run of the solver and never changes a proof. When this run finds no answer, the warning is on the member: *The solver could not find what the contracts of '...' depend on*. The member is still proved, but nothing is known of its coverage. It happens above all with nonlinear arithmetic.

## The data

The build also writes a JSON file for each member next to the page, for the tools:

| Property | Meaning |
| --- | --- |
| `member` | The name of the member |
| `state` | `analyzed`, `noContract` (no postcondition), `notProved` (its verification fails), `unknown` (the second run finds no answer), `notVerified` (`[NotVerified]`), `ghost` (ghost code that contains an `assume`) or `contractsFor` (a `contracts for` block) |
| `isPure` | The member is a pure function |
| `path`, `line`, `column`, `endLine`, `endColumn` | The position, which starts at 1 |
| `values` | The position of each value, with `isUsed` |
| `assumptions` | The position of each `assume` |
