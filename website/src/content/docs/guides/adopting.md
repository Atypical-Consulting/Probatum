---
title: Adopting Probatum in an existing project
description: Introduce contracts step by step with [NotVerified], contracts for blocks and otherwise guards, and know what the proofs trust along the way.
sidebar:
  order: 1
---

Probatum is designed for progressive adoption: verified and unverified code live in the same project, and you decide which types are proved. There is no permissive mode that weakens the proofs: you adopt by choosing the **scope** of verification, not by relaxing it.

## 1. Switch the compiler

Add the package without `VerifyContracts`:

```xml
<ItemGroup>
  <PackageReference Include="Probatum" Version="1.*" PrivateAssets="all" />
</ItemGroup>
```

The package now replaces the compiler, but the contracts are not enabled. Build and run your tests: without the contracts, the compiler of Probatum behaves exactly like Roslyn.

One exception: `LangVersion=preview` enables the syntax of contracts with this compiler. A project that uses it may then see the warning `FV0048` where a method named `assert`, `assume` or `reveal` is called.

## 2. Turn the proofs on, with everything excluded

Set `<VerifyContracts>true</VerifyContracts>`. From now on, every member of the project is verified, and a typical existing project produces many errors: calls to the BCL without contracts (`FV0038`), unsupported constructs (`FV0049`), possible null dereferences and overflows.

Start from a project that builds: put `[NotVerified]` on the types (classes, structs, interfaces) or on individual members (methods, properties, constructors) that you are not verifying yet. The attribute is in the namespace `Probatum.Contracts`, imported by the package.

```csharp
[NotVerified]
public static class ReportExporter
{
    // I/O, LINQ, string formatting: not verified for now
}
```

:::note
`[NotVerified]` takes the code out of the proof, not out of the program. Its contract, if it has one, is still assumed by its callers, without proof.
:::

## 3. Verify one type at a time

Remove `[NotVerified]` from one type, build, fix, repeat. Good first candidates:

- types with pure logic and few dependencies: calculations, parsers of simple formats, state machines, value objects;
- types whose correctness matters most: money, limits, indexes.

For each type:

1. Fix the errors that need no contract: possible overflows, null dereferences, indexes out of range. These are real defects or missing assumptions.
2. Write the preconditions that the code relies on (`requires`). Add `otherwise` to the preconditions of public members: their callers may not be verified.
3. Write the postconditions that callers need (`ensures`), and the invariants of the class.
4. Mark as `pure` the properties and methods that contracts must call.

## 4. Handle dependencies

A call from verified code to a member without a contract is an error. Three ways out:

- **Write a `contracts for` block** for the library member, stating only what you need. It is trusted, so keep it small and check it against the documentation of the library. See [contracts for](/Probatum/language/boundaries/#contracts-for).
- **Give a contract to your own unverified member** and keep it `[NotVerified]`: its callers can use it, and it is trusted.
- **Move the call** to a `[NotVerified]` member, typically at the edges of the program (input, output, logging).

Verified code can call a library verified with Probatum without extra work: its contracts travel with its assembly. See [Contracts across assemblies](/Probatum/language/boundaries/#contracts-across-assemblies).

## 5. Keep track of what is trusted

As the verified part grows, the trusted part should shrink. At any time, the proofs rely on:

| Trusted | Where to look |
| --- | --- |
| each `assume` | warning `FV0046` in the build output |
| the contract of each `[NotVerified]` member | search for `[NotVerified]` |
| each `contracts for` block | search for `contracts for`, including in packages of contracts |
| the contracts of referenced assemblies | the projects and packages you reference |
| the solver and the compiler | Z3 5.5.0, pinned and checked |

See [Trust and soundness](/Probatum/reference/trust-and-soundness/) for the details.

## Practical advice

- Expect the first errors in a type to be about nullability and overflow. They are often the most valuable ones.
- Keep `[NotVerified]` at the boundary of the program, not in the middle of the logic.
- Constructs that are not supported in v1 (`async`, `yield`, floating point, `Span<T>`, `lock`, interpolated strings...) belong in `[NotVerified]` members. See [Known limits](/Probatum/reference/limits/).
- While a type is not finished, a failed proof stops the build. Work on one type at a time, and keep `[NotVerified]` on the others until they are ready.
