---
name: probatum-fix-proof
description: Diagnose and fix a failed Probatum proof. Use when a dotnet build of a Probatum project fails with an FVxxxx error (FV0001 precondition, FV0002 postcondition, FV0006 assertion, FV0008/FV0009 loop invariant, FV0011 class invariant, FV0016 modifies, FV0024 index, FV0028 overflow, FV0029 null, FV0037 exception, FV0038 missing contract, FV0041 solver resource limit, FV0049 not supported, FV0050 solver missing...) or a CS9900 malformed contract, when the output says "might not hold" or "possible counterexample", or when the user asks why a contract does not verify or how to make a proof go through.
---

# Fixing a failed Probatum proof

A failed proof is a compiler error `FVxxxx`. "Might not hold" means the verifier found no proof: usually the code or the contract is wrong, sometimes the proof needs a stepping stone. For every code, message and hint, see [reference.md](reference.md).

## Non-negotiable rule

Never make a proof pass by weakening what is proved. Unless the user explicitly asks for it, do **not**:

- add `assume` (it is trusted without proof, warning `FV0046`; `assume false;` proves anything);
- remove or weaken an `ensures`, a class `invariant`, or a loop invariant that a postcondition depends on;
- strengthen a `requires` beyond what callers can establish, just to silence the body;
- add `[NotVerified]` to hide a failure, or move logic to a `[NotVerified]` member;
- write a `contracts for` block that claims more than the library documents;
- use `unchecked(...)` to hide an overflow that is not meant to wrap;
- treat `FV0041` (resource limit) as success. A solver that gives up is a failure: the code is not proved.

FV errors cannot be suppressed (`NoWarn`, `#pragma`, `.editorconfig` have no effect), and trying is the wrong fix. If the only way forward seems to need one of the moves above, or the contract itself looks wrong (it contradicts the intended behaviour), stop and ask the user, showing the counterexample.

## Workflow

1. Build: `dotnet build 2>&1 | grep -E "error|warning FV"`. Fix the **first** error of a member first; fixing one can reveal the next one in the same member.
2. Read the error: position, code, message, counterexample.
3. Replay the counterexample against the code and the contract. Decide which is wrong: the **code** (a real bug: fix the code), the **contract** (too strong `ensures`, missing `requires`: fix with the user's intent in mind), or the **proof** (true but unproved: add a stepping stone).
4. Apply the smallest fix, rebuild, repeat until the build is clean.

## Anatomy of an error

```
Account.cs(26,17): error FV0011: The invariant of 'Bank.Account' might not hold on exit (possible counterexample: amount = 1000001)
```

| Part | Meaning |
| --- | --- |
| `Account.cs(26,17)` | position of the proof obligation |
| `FV0011` | diagnostic code |
| message | what could not be proved |
| `possible counterexample: amount = 1000001` | values of parameters, locals and terms such as `a.Length` for which the condition can be false |

Where errors are reported:

- precondition (`FV0001`): at the **call site** (also for passing a maybe-null value to a non-nullable parameter);
- postcondition, loop invariant, subset constraint: on the **clause**;
- class invariant on exit (`FV0011`): on the **method signature**;
- `FV0049`: on the member signature or the statement; the rest of the member is not analyzed, so expect new errors after you move the construct out;
- everything else: on the statement or expression.

The counterexample is "possible": a state the solver could not rule out, maybe partial (no fields of every object), sometimes absent. With quantifiers it may be spurious, which is a hint that the proof needs help rather than that the code is wrong.

## Usual fixes by diagnostic

| Code | Meaning | Usual fix |
| --- | --- | --- |
| `FV0001` | callee's `requires` not established at the call | test before the call, add a `requires` to the caller, or strengthen the `ensures` of the code that produced the argument |
| `FV0002` | `ensures` not established | most often a loop invariant too weak or a callee `ensures` that says too little (callees are known only by their contract); otherwise a missing `requires` or a real bug |
| `FV0003` | `throws E ensures Q` false when `E` is thrown | throw before changing state, or weaken `Q` only if the user agrees |
| `FV0004` / `FV0005` | override breaks base `ensures` / strengthens base `requires` | make the override respect the base contract; a class with an invariant implementing an interface hits `FV0005` when the interface does not require the invariant |
| `FV0006` | `assert` not proved | add the missing intermediate facts or a lemma call before it |
| `FV0007` | a `calc` step not proved | split the step, or add a hint `== { Lemma(x); } expr` |
| `FV0008` | loop invariant false before the first iteration | fix the initialization or the invariant (`i >= 1` with `i = 0`) |
| `FV0009` | loop invariant not preserved by one iteration | strengthen the invariant: add bounds (`i <= n`), facts about what the body does not change, the processed prefix (`forall k in 0..i => ...`) |
| `FV0010` | collection written during its `foreach` | use a `for` loop with an index |
| `FV0011` | class invariant false on exit of a public method | restore the invariant on every path, including early returns and throws; check `requires` that bound inputs |
| `FV0012` | public call on `this` while the invariant is broken | restore the invariant before the call, or call a private helper with explicit contracts |
| `FV0013` | `owned` object returned or stored elsewhere | return a copy or a ghost model |
| `FV0014` | termination not proved | add `decreases e` with `e >= 0` decreasing at each iteration/call; use `decreases m, n` for lexicographic measures |
| `FV0016` | write outside `modifies` | add the object to `modifies`, or prove it is fresh or distinct (`requires c != d`) |
| `FV0017` | read outside `reads` of a pure function | add the object (or `Repr`) to `reads` |
| `FV0018` | non-pure member used in a contract | mark it `pure` (in `contracts for`, write `pure` on the method), or use a pure property |
| `FV0020` | lambda for a `pure Func` can fail or write | make it total: bound indexes, avoid `!`, no writes |
| `FV0022` | ghost value used in compiled code | compute the value in compiled code; ghost cannot flow back, including into `otherwise` conditions |
| `FV0024` | index might be out of range | `requires 0 <= i && i < a.Length`, a test, or an invariant bound; in contracts, an earlier clause can establish it |
| `FV0027` | divisor might be zero | test or `requires b != 0` |
| `FV0028` | overflow or narrowing cast | `requires` bounds, rewrite (`lo + (hi - lo) / 2`), use `integer`, or `unchecked(...)` only if wrapping is the intended semantics |
| `FV0029` / `FV0030` | possible null dereference / unproved `!` | test for null or `requires x != null`; `null!` is never accepted |
| `FV0031` | non-nullable field not set by a constructor | initialize it in every constructor or make it nullable |
| `FV0032` | `new T[n]` with non-nullable `T` | collection expression, `Arrays.Create(n, i => ...)`, or `T?[]` |
| `FV0033` | value may violate a subset type | prove the constraint at the assignment, argument or return |
| `FV0035` | `switch` not exhaustive over a `closed` type | add the missing cases, or a `requires t is ...` |
| `FV0037` | exception thrown or propagated without declaration | declare with `throws E` or `otherwise E`, catch it, or prove it cannot happen (for casts: test with `is`) |
| `FV0038` | call to a member without contract | move the call to a `[NotVerified]` edge member, write a minimal `contracts for` block, or give your `[NotVerified]` member a contract |
| `FV0039` | contract mentions a less visible member | expose it through a public `pure` property or `ghost` member |
| `FV0041` | solver resource limit exceeded | not proved: split the proof (see below) |
| `FV0049` | construct outside v1 (a task that is not awaited at once, an iterator that is not the collection of a `foreach`, interpolated string with a format or an object, recursive local function...) | move it to a `[NotVerified]` member with a contract |
| `FV0050` | solver missing or not Z3 5.5.0 | setup problem: see the `probatum-setup` skill |
| `CS9900` | malformed contract | fix the syntax (e.g. `otherwise` must be followed by an exception type; one out-of-band contract per member) |

## Helping the solver

Use these when the code and contract are right but the proof does not go through (`FV0002`/`FV0006` on something true, `FV0041`).

**Stepping-stone `assert`.** Each proved `assert` is assumed afterwards and splits the proof.

```csharp
public static int Stepwise(int x)
    requires 0 <= x && x <= 10
    ensures result <= 100
{
    int y = x * x;
    assert y <= 100;
    return y;
}
```

**Strengthen the loop invariant.** After the loop only the invariant and the negated condition are known.

```csharp
public static int CountUp(int n)
    requires n >= 0
    ensures result == n
{
    int i = 0;
    while (i < n)
        invariant 0 <= i && i <= n   // with only i >= 0, the ensures fails (FV0002)
    {
        i++;
    }
    return i;
}
```

**Lemma.** For facts that need induction or more unfoldings than the fuel (2) gives. The verifier never evaluates calls on literals: `Sum(10) == 55` needs a lemma.

```csharp
public static pure integer Sum(integer n)
    requires n >= 0
    decreases n
    => n == 0 ? 0 : n + Sum(n - 1);

public static lemma void SumFormula(integer n)
    requires n >= 0
    decreases n
    ensures 2 * Sum(n) == n * (n + 1)
{
    if (n > 0) SumFormula(n - 1);
}

public static void UseLemma()
{
    SumFormula(10);
    assert Sum(10) == 55;
}
```

**`assert P by { ... }`.** Proves `P` with the block; the facts inside do not leak into the rest of the proof (keeps the context small).

**`calc`.** Checks a chain of equalities step by step; a failing step is reported alone (`FV0007`). Put lemma calls as hints: `== { SumFormula(n); } expr`.

**`opaque` / `reveal`.** Make a large `pure` definition opaque (known only by its contract) and `reveal F;` it only where needed. `[Fuel(n)]` raises the unfolding depth of one function.

```csharp
public static opaque pure int Secret(int x)
    requires 0 <= x && x <= 1000
    => x + 1;

public static void UseSecret()
{
    reveal Secret;
    assert Secret(1) == 2;
}
```

**Triggers.** For `FV0047` (no trigger), give one: `forall integer x [trigger F(x)] => ...`, or rewrite the quantifier around a function call.

**Split the method.** Each method is proved alone, against the contracts of the others. Extract a helper with a precise contract.

**Aliasing.** A failing `ensures` about another object, or `FV0016`, often means two references may be the same object: add `requires c != d`, or prove freshness with `ensures fresh(result)`.

## Look at the translation

For a hard case, dump the intermediate language and the SMT query of each member:

```xml
<PropertyGroup>
  <Features>contractsDumpIvl=$(MSBuildProjectDirectory)/obj/ivl;contractsDumpSmt=$(MSBuildProjectDirectory)/obj/smt</Features>
</PropertyGroup>
```

One `.ivl` and one `.smt2` file per member; the `.smt2` runs on Z3 5.5.0 directly. Remove the flags when done.

## `FV0051` is not a failed proof

The warning `FV0051` (`NotCoveredByContract`) only appears with `VerifyContractsCoverage`. The member is proved, but no contract describes one of its values. Use the `probatum-coverage` skill, and never silence it with a clause copied from the body.

## Report to the user

When done, say which errors were real bugs in the code, which were missing or wrong contracts, and which needed proof help. List any `assume`, `[NotVerified]` or `contracts for` you added, since each is trusted without proof.
