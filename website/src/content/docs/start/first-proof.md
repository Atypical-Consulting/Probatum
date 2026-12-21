---
title: Your first proof
description: Prove a bank account that can never be overdrawn, break it, read the error and its counterexample, and fix it.
sidebar:
  order: 3
---

This tutorial builds the sample of the repository, [`samples/Bank`](https://github.com/Atypical-Consulting/Probatum/tree/features/contracts/samples/Bank): an account whose balance can never be negative nor exceed a limit. The compiler proves it.

## Create the project

```bash
dotnet new console -n Bank
cd Bank
```

Edit `Bank.csproj`:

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

## Write the account

Create `Account.cs`:

```csharp
namespace Bank;

public sealed class Account
{
    public const int Limit = 1_000_000;

    private int _balance;

    invariant 0 <= _balance && _balance <= Limit;

    public pure int Balance => _balance;

    public Account()
        ensures Balance == 0
    {
    }

    public void Deposit(int amount)
        requires 0 < amount && amount <= Limit - Balance otherwise ArgumentOutOfRangeException
        modifies this
        ensures Balance == old(Balance) + amount
    {
        _balance += amount;
    }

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

Each part has a role:

- `invariant 0 <= _balance && _balance <= Limit;` is a **class invariant**. The constructor must establish it, and every public method may assume it on entry and must restore it on exit. See [Class invariants](/Probatum/language/class-invariants/).
- `public pure int Balance` is a **pure** property: it has no side effect, so contracts can use it. The contract of a public method can only mention members that are at least as visible as the method, which is why the contracts use `Balance` and not `_balance`.
- `requires` is a **precondition**: the caller must prove it. With `otherwise ArgumentOutOfRangeException`, the compiler also generates a run-time check that throws this exception, for callers that are not verified.
- `modifies this` says that the method may change the state of this object, and nothing else.
- `ensures` is a **postcondition**: the method must make it true when it returns. `result` is the returned value, and `old(Balance)` is the value of `Balance` on entry.

## Write the program

Replace `Program.cs` with:

```csharp
namespace Bank;

[NotVerified]
public static class Program
{
    public static void Main()
    {
        var account = new Account();
        account.Deposit(100);
        Console.WriteLine($"30 withdrawn: {account.TryWithdraw(30)}, balance {account.Balance}");
        Console.WriteLine($"90 withdrawn: {account.TryWithdraw(90)}, balance {account.Balance}");

        try
        {
            account.Deposit(-5);
        }
        catch (ArgumentOutOfRangeException)
        {
            Console.WriteLine("A negative deposit is refused");
        }
    }
}
```

`[NotVerified]` takes the class out of the proofs. It stands for code that does not use contracts: `Console.WriteLine` has no contract, and interpolated strings are not supported in verified code. The `otherwise` guards protect the account from it.

## Build and run

```bash
dotnet run
```

The build proves the account, then the program runs:

```
30 withdrawn: True, balance 70
90 withdrawn: False, balance 70
A negative deposit is refused
```

The last line comes from the guard of `Deposit`: `Main` is not verified, so nothing stopped it from passing `-5`, and the guard threw `ArgumentOutOfRangeException` before the body ran.

## Break it

In `TryWithdraw`, remove the test of the balance:

```csharp
    public bool TryWithdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures result == (old(Balance) >= amount)
        ensures Balance == (result ? old(Balance) - amount : old(Balance))
    {
        _balance -= amount;
        return true;
    }
```

Build again. The project does not compile any more:

```
Account.cs(26,17): error FV0011: The invariant of 'Bank.Account' might not hold on exit (possible counterexample: amount = 1000001)
```

## Read the error

- `Account.cs(26,17)` is the signature of `TryWithdraw`. An invariant that does not hold on exit is reported on the signature of the method that breaks it.
- `FV0011` is `InvariantMightNotHoldOnExit`. The [diagnostics reference](/Probatum/reference/diagnostics/) lists every code.
- `The invariant of 'Bank.Account'` is the class invariant `0 <= _balance && _balance <= Limit`.
- `possible counterexample: amount = 1000001` gives values of the parameters for which the solver found the invariant false. The invariant allows a balance of at most `Limit`, 1,000,000. Withdrawing 1,000,001 always makes the balance negative.

The counterexample is "possible": it is a state that the solver could not exclude, not a trace of a real execution. It is usually the fastest way to understand the error.

## Fix it

Put the test back:

```csharp
        if (amount > _balance)
            return false;
```

The build succeeds again. The fix is checked for every possible balance and every possible amount, not only for the values of a test.

## Call it from verified code

The `otherwise` guards are for callers that are not verified. A verified caller must prove the precondition instead. Add `Gifts.cs`:

```csharp
namespace Bank;

public static class Gifts
{
    public static Account Open()
        ensures result.Balance == 50
    {
        var account = new Account();
        account.Deposit(50);
        return account;
    }
}
```

It builds: the verifier knows from the constructor that the balance is 0, so `0 < 50 && 50 <= Limit - 0` holds, and from the postcondition of `Deposit` that the balance is then 50. Change `Deposit(50)` to `Deposit(0)` (and the `ensures` to `result.Balance == 0`), and the build fails at the call:

```
Gifts.cs(9,9): error FV0001: The precondition of 'Bank.Account.Deposit(int)' might not hold here
```

The verifier never reads the body of `Deposit` to check `Open`: it only uses its contract. This is what makes the proofs modular.

## Next steps

- [The tutorial](/Probatum/tutorial/) builds a lending library in eight lessons, from a first contract to datatypes, lemmas and exceptions.
- [Method contracts](/Probatum/language/method-contracts/) covers `requires`, `ensures`, `otherwise` and `old` in detail.
- [Reading a failed proof](/Probatum/guides/reading-errors/) explains what to do when a proof fails.
- [Adopting Probatum](/Probatum/guides/adopting/) shows how to start in an existing project.
