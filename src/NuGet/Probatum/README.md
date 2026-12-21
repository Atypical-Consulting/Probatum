# Probatum

C# with contracts that the compiler proves. Probatum is a fork of [Roslyn](https://github.com/dotnet/roslyn) with a formal verifier, in
the spirit of [Dafny](https://dafny.org): preconditions, postconditions, invariants, ghost code and lemmas, proved by the Z3 solver
during the build.

## Use it

```xml
<ItemGroup>
  <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
</ItemGroup>
<PropertyGroup>
  <VerifyContracts>true</VerifyContracts>
</PropertyGroup>
```

```csharp
public sealed class Account
{
    private int _balance;

    invariant 0 <= _balance;

    public pure int Balance => _balance;

    public bool TryWithdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures result == (old(Balance) >= amount)
    {
        if (amount > _balance)
            return false;

        _balance -= amount;
        return true;
    }
}
```

Remove the test of the balance, and the build fails with `FV0011`, and the counterexample that the solver found.

- The first build downloads Z3 5.5.0 into the cache of the user and checks its SHA-256 hash. Set `ProbatumSolverPath`, or the
  environment variable `PROBATUM_SOLVER`, to use another copy.
- `[NotVerified]` excludes a type or a member, so that an existing project adopts the contracts step by step.
- Without `VerifyContracts`, the package only replaces the compiler: the contracts are not enabled.

Documentation: https://atypical-consulting.github.io/Probatum/ · Source: https://github.com/Atypical-Consulting/Probatum

Probatum is experimental, and it is not a Microsoft product.
