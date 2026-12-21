---
name: probatum-contracts
description: Write Probatum contracts that the Probatum compiler proves for C# code - requires, ensures, old, otherwise, throws, modifies, reads, fresh, class invariant, owned, pure, ghost, lemma, loop invariant, decreases, quantifiers, seq/set/map, subset types, closed record datatypes, contracts for blocks. Use when the user asks to specify, annotate, add pre/postconditions or loop invariants to, or formally verify C# code with Probatum, when writing new code in a project that has VerifyContracts set to true, or when asked what the contract syntax is or whether a construct (float, async, LINQ, string interpolation...) can be verified.
---

# Writing Probatum contracts

Probatum is a C# compiler (a Roslyn fork) that proves contracts at build time. A clean `dotnet build` means every contract of every verified member is proved. A failed proof is an `FVxxxx` build error; to fix one, use the `probatum-fix-proof` skill. Longer verified examples (class invariant, dynamic frames, datatypes, `contracts for` on `List<T>`, lemma with `calc`) are in [examples.md](examples.md).

## Ground rules

- **Placement.** Clauses go after the signature and any `where` constraints, before the body `{ ... }` or `=> ...`. No semicolon after a clause, except on a member without a body (interface member, member of a `contracts for` block).
- **Order.** Clauses are read top to bottom. Each must be well formed (no index out of range, null dereference or division by zero); a later clause may rely on an earlier one.
- **Modularity.** A call is known only by its contract: prove its `requires`, forget what its `modifies` allows it to change, assume its `ensures`. The body is never consulted, except for `pure` functions (unfolded 2 levels).
- **Arithmetic.** In contracts and ghost code, arithmetic is mathematical (no overflow). In compiled code every overflow, narrowing cast and division by zero must be proved impossible; `unchecked(...)` opts into wrapping and is modelled exactly. `/` and `%` truncate toward zero everywhere.
- **Nullability.** With `<Nullable>enable</Nullable>`, a non-nullable parameter is an implicit precondition and nullable warnings become proof errors.
- **Everything is verified** unless a type or member has `[NotVerified]`. Verified code may only call members that have a contract.
- **Never weaken to pass.** Do not add `assume`, drop or weaken an `ensures`, or add `[NotVerified]` to get a green build unless the user asks. See `probatum-fix-proof`.

## Cheat sheet

| Construct | Form | Notes |
| --- | --- | --- |
| precondition | `requires P` | caller proves it; several clauses are joined with "and" |
| runtime guard | `requires P otherwise E` | also generates `if (!P) throw new E()`; verified callers must still prove `P`; `E` is a non-abstract exception with an accessible parameterless ctor; no ghost state in `P` |
| postcondition | `ensures Q` | `result` is the return value; not in a `void` method (`FV0044`) |
| exceptional post | `throws E ensures Q` / `throws E` | the method may throw `E` (and subclasses); `Q` holds when it does |
| entry state | `old(e)` | only in `ensures`, body, loop invariants; never in `requires` (`FV0042`) |
| state at label | `old@L(e)` | needs a C# label `L:` in scope |
| write frame | `modifies this, a, c` | objects, arrays or a ghost `set<object>`; no `modifies` = writes nothing that existed before |
| read frame | `reads a, Repr` | on `pure` functions; instance pure members read `this` implicitly |
| allocation | `fresh(result)`, `fresh(Repr - old(Repr))` | new objects are never aliases of old ones |
| no change | `unchanged(c)` | fields of `c` equal their entry values |
| loop clauses | `invariant P`, `decreases e`, `modifies S` | between the loop header and its body |
| foreach counter | `ghost index i` | number of iterations done, usable in invariants |
| termination | `decreases e`, `decreases m, n`, `decreases *` | inferred for simple loops; `*` only in a method itself `decreases *` |
| class invariant | `invariant P;` (member) | assumed on entry and proved on exit of every public method and after every ctor |
| owned field | `private readonly owned int[] items;` | covered by `modifies this`; must not escape (`FV0013`) |
| pure member | `public pure int Count => count;` | no heap writes, total; the only kind of call allowed in contracts |
| unfolding | `[Fuel(n)]`, `opaque pure`, `reveal F;` | default fuel 2; opaque = fuel 0 until revealed |
| ghost | `ghost int g`, `public ghost seq<int> Model;`, ghost method | erased at compile time; cannot flow into compiled values |
| lemma | `static lemma void L(...) requires ... ensures ...` | a theorem; body is the proof; recursion = induction |
| proof statements | `assert P;`, `assert P by { ... }`, `calc { ... }`, `forall k in a..b ensures P { ... }` | ghost; a proved `assert` is assumed afterwards |
| trusted fact | `assume P;` | warning `FV0046`; avoid |
| logic | `A ==> B`, `A <==> B`, `x in S` | `==>` is lowest precedence, right associative |
| quantifiers | `forall k in 0..n => P`, `exists k in 0..n => P`, `forall integer x => P` | ranges are half-open; unbounded ones are ghost only (`FV0023`) |
| trigger | `forall integer x [trigger F(x)] => ...` | when the verifier warns `FV0047` |
| comprehensions | `sum k in 0..n => e`, `count ...`, `min ...`, `max ...` | `sum`/`count` are `integer`; `min`/`max` need a non-empty range |
| math types | `integer`, `seq<T>`, `set<T>`, `multiset<T>`, `map<K,V>` | literals are collection expressions: `[1, 2]`, `[]` |
| models of arrays | `a[..]`, `a[..n]`, `multiset(a[..])` | ghost views of an array's content |
| map update | `m with { [k] = v }` | `m[k]` needs `k in m` (`FV0025`) |
| subset type | `type Nat = int n where n >= 0;` | namespace level; plain `int` at run time |
| datatype | `public closed record T { public sealed record A : T; ... }` | needs `<LangVersion>preview</LangVersion>` on net10.0 |
| library contract | `contracts for System.Math { ... }` | trusted, not proved: keep it minimal and true |
| pure delegate | `pure Func<int, int> f` | the only way to accept a lambda in verified code |
| non-null array | `["a", "b"]`, `Arrays.Create(n, i => ...)` | `new string[n]` is refused (`FV0032`) |
| opt out | `[NotVerified]` on a type or member | its contract, if any, is trusted by callers |

## Choosing a contract

1. **Preconditions:** write what the body relies on and cannot check itself: bounds that prevent overflow, valid indexes, non-zero divisors, object state. Prefer the weakest `requires` that lets the body be proved.
2. **Public API:** add `otherwise E` to `requires` of public members that unverified code may call (for example `ArgumentOutOfRangeException`, `ArgumentNullException`, `InvalidOperationException`).
3. **Postconditions:** write what callers need to know, in terms they can read. Exact results (`result == a + b`) beat vague ones (`result > 0`) because callers can derive more.
4. **Visibility:** a `requires`/`ensures` may only mention members at least as visible as the method (`FV0039`). Expose private state through a public `pure` property or a public `ghost` member. Invariants and predicate bodies may read private fields.
5. **Frames:** every method that writes existing objects needs `modifies`. Add `requires c != d` when two parameters must not alias.
6. **Loops:** every loop needs invariants that, together with the negated condition, imply the postcondition. Always bound the index (`0 <= i && i <= n`).

## Methods

```csharp
public static int Abs(int x)
    requires x != int.MinValue
    ensures result >= 0
    ensures result == x || result == -x
{
    return x < 0 ? -x : x;
}

public static int Mid(int lo, int hi)
    requires 0 <= lo && lo <= hi
    ensures result == (lo + hi) / 2   // mathematical: no overflow in a contract
    => lo + (hi - lo) / 2;            // (lo + hi) / 2 here would be FV0028

public static int Divide(int a, int b)
    requires b != 0 otherwise DivideByZeroException
    requires !(a == int.MinValue && b == -1) otherwise OverflowException
    ensures result == a / b
    => a / b;

public static int Hash(int h, int x) => unchecked(h * 31 + x);   // wrapping is intended
```

## Classes: invariant, pure properties, modifies this

```csharp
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

- The invariant may be broken inside a method, but a public call on `this` while it is broken is `FV0012`.
- Private methods do not get the invariant: give them explicit `requires`/`ensures`.
- For structures shared between objects (lists of nodes, graphs), use explicit dynamic frames (`Repr`, `Valid()`, `Model`): see [examples.md](examples.md).

## Frames and aliasing

```csharp
public class Cell
{
    public int Value;

    public Cell(int v)
        ensures Value == v
    {
        Value = v;
    }
}

public static class CellOps
{
    public static void Set(Cell c, int v)
        modifies c
        ensures c.Value == v
    {
        c.Value = v;
    }

    public static void Preserve(Cell c, Cell d)
        requires c != d   // without this, d may be c and the ensures fails
        modifies c
        ensures d.Value == old(d.Value)
    {
        Set(c, 5);
    }

    public static Cell Make(int v)
        ensures fresh(result)
        ensures result.Value == v
        => new Cell(v);

    public static pure int Get(Cell c)
        reads c
        => c.Value;
}
```

## Loops

```csharp
public static int IndexOf(int[] a, int x)
    ensures -1 <= result && result < a.Length
    ensures result >= 0 ==> a[result] == x
    ensures result == -1 ==> forall k in 0..a.Length => a[k] != x
{
    for (int i = 0; i < a.Length; i++)
        invariant 0 <= i && i <= a.Length
        invariant forall k in 0..i => a[k] != x
    {
        if (a[i] == x) return i;
    }
    return -1;
}

public static integer SumAll(int[] a)
    ensures result == sum k in 0..a.Length => a[k]
{
    integer s = 0;
    foreach (var x in a)
        ghost index i
        invariant s == sum k in 0..i => a[k]
    {
        s += x;
    }
    return s;
}
```

- After a loop the verifier knows only the invariants and the negated condition. Write the invariant as "what the postcondition says, restricted to the part already processed" (`0..i` instead of `0..a.Length`).
- In a method with `yield` that returns `IEnumerable<T>`, `result` is the `seq<T>` of its elements; in the loop invariants of its body, it is what has been yielded so far. Call it only as the collection of a `foreach`. No `throws`, `modifies` or `decreases *`, and no `yield return` in a `try` or in a `foreach` over an array or a collection (use a `for`).
- `foreach` works on arrays, on spans, on calls of iterators and on types with a ghost `seq` `Model` (via `contracts for`). Do not modify the collection inside it (`FV0010`).
- `Span<T>` and `ReadOnlySpan<T>` are windows on an array. `modifies s` and `reads s` cover only the elements of the span; write a part as `modifies s.Slice(0, n)`, because `s[i..j]` is a `seq` in a contract. Two spans can overlap. `stackalloc` without initializer has unknown content: call `Clear()`.
- A loop inherits the method's `modifies`; give the loop its own `modifies S` when it writes only part of the frame, or it forgets everything else.
- `decreases` is inferred for `i < n; i++` style loops and for a decreasing parameter. Otherwise write one; `while (true)` servers need `decreases *` on the loop and on the method.

## Pure functions, ghost state, lemmas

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
    if (n > 0) SumFormula(n - 1);   // induction hypothesis
}

public static int CountSteps(int n)
    requires 0 <= n && n <= 1000
    ensures result == n
{
    int i = 0;
    ghost integer steps = 0;
    while (i < n)
        invariant 0 <= i && i <= n
        invariant steps == i
    {
        i++;
        steps = steps + 1;
    }
    return i;
}
```

- A `pure` member must not write the heap (`FV0019`), must be total (prove its indexes, divisions, dereferences) and must declare what it reads (`FV0017`).
- Calls to non-pure members are refused in contracts (`FV0018`).
- The verifier does not compute: `Sum(100) == 5050` needs a lemma call, not more fuel.
- A lemma may not write the heap (`FV0021`). A `pure` function whose body reads ghost state is ghost.

## Specification types and subset types

```csharp
type Nat = int n where n >= 0;

public static class Specs
{
    public static Nat Half(Nat n) => n / 2;

    public static void SwapEnds(int[] a)
        requires a.Length > 0
        modifies a
        ensures multiset(a[..]) == old(multiset(a[..]))
    {
        (a[0], a[a.Length - 1]) = (a[a.Length - 1], a[0]);
    }

    public static void Models()
    {
        ghost seq<int> s = [1, 2, 3];
        assert (s + [4])[3] == 4;
        ghost map<string, int> d = [];
        d = d with { ["a"] = 1 };
        assert "a" in d && d["a"] == 1;
    }
}
```

## Exceptions and nullability

- A method may only throw what it declares with `otherwise` or `throws` (`FV0037`), including exceptions propagated from calls and failing downcasts (test with `is` first).
- Programming errors (`IndexOutOfRangeException`, `NullReferenceException`, `DivideByZeroException`, overflow) are never declared: prove they cannot happen.
- In `catch (E)`, the exceptional postcondition of the call that threw is known.
- `s!` must be proved non-null (`FV0030`); `null!` is always refused. `new string[n]` is refused (`FV0032`): use `["a"]`, `Arrays.Create(n, i => "x")` or `string?[]`. Every non-nullable field must be set by every constructor (`FV0031`).

```csharp
public static int LenOrZero(string? s)
    ensures s == null ==> result == 0
    => s == null ? 0 : s.Length;

public static int Len(string s) => s.Length;

public static int LenChecked(string? s)
    requires s != null
    => Len(s!);   // the standard nullable analysis ignores requires: write s!, the verifier proves it
```

## Calling code you did not write

- Built-in contracts (the prelude) only cover: `object` members, `string.Length`, the `string` indexer, `string.IsNullOrEmpty`, arrays, `Arrays.Create`, and the constructors of common exceptions (`ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `InvalidOperationException`, `NotSupportedException`, `OverflowException`, `DivideByZeroException`, `KeyNotFoundException`, ...).
- The usual members of `Math` and `MathF` (`Abs`, `Min`, `Max`, `Clamp`, `Sign`, `Floor`, `Ceiling`, `Truncate`, `Round`, `Sqrt`) have a contract and work in contracts too. A `contracts for` block replaces it.
- Any other call (BCL, LINQ, `Console`, NuGet, an unverified member without contract, a plain `Func`) is `FV0038`. Options, in order of preference: move the call to a `[NotVerified]` member at the edge of the program; write a small `contracts for` block; give your own `[NotVerified]` member a contract.
- A `contracts for` member must match a real member's signature (`FV0040`); a member may have only one out-of-band contract in the compilation (`CS9900`). Search the project for an existing `contracts for` block of the type before adding one.

```csharp
contracts for System.Math
{
    public static int Abs(int value)
        requires value != int.MinValue otherwise OverflowException
        ensures result >= 0
        ensures result == value || result == -value;
}

public static class UsesMath
{
    public static int Distance(int a, int b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        ensures result >= 0
        => Math.Abs(a - b);

    public static int ApplyPure(pure Func<int, int> f) => f(1);

    public static int UseApply() => ApplyPure((x) => x / 2);
}
```

A `contracts for` block is trusted like an `assume`: state only what the library documentation guarantees.

## Before you say that the specification is complete

A green build does not say what the contracts leave out. When the task was to specify a member, a class or a project, finish with the `probatum-coverage` skill: it finds the values that no contract describes.

## Not supported in verified code (v1)

These are refused with `FV0049` (`NotSupportedInVerifiedCode`); put them in `[NotVerified]` members and give those members a contract if verified code calls them:

- `%` of `double` and `float`, and their conversions from and to `decimal` and `integer` (the rest works: they round in contracts as in code, a parameter can be NaN unless a comparison excludes it, a divisor must be != 0, conversions to integers need bounds, `assert sum <= 200;` gives the solver the exact bound of a rounded sum; `decimal` is exact in contracts and rounded in code, its `%` and its conversions to integers are exact and truncate); interpolated strings in contracts and `pure` members, or with a format, an alignment or a hole that is not a `string`, `bool`, `char`, `decimal` or integer (elsewhere they work: the text is non-null and otherwise unknown); local functions that are recursive, generic or converted to a delegate (the others work without contract: the body is inserted at each call); events;
- a task that is not awaited where it is created, a method that returns a task without `async`, `async void`, `await` in a `foreach` (`x = await F(...)` works: `result` is the awaited value, and after the `await` only locals, values already read and `readonly` fields are known: other code can have changed every object); `await foreach` and asynchronous iterators; `Memory<T>`, the `ref struct` types of the project, a span over a `string`, `ref s[0]`, variables of type `Index` or `Range`, `unsafe`, pointers; `lock`, threads, `volatile`; `dynamic`, reflection;
- user-defined operators on nullable values, array covariance, conversion from `object` to `string` or a value type;
- `ref`/`out` arguments that are not distinct locals or parameters;
- datatype equality in compiled code when a component's class can redefine `Equals`; generic datatypes containing ever larger instances of themselves.

Lambdas are only accepted as arguments of `pure Func<...>` parameters (verified pure and total, `FV0020`).

## Toolchain notes

- On `RootOk(Tree t) requires t is Tree.Node => t switch { Tree.Node(...) => ... }` the standard compiler still warns `CS8509`; the proof (`FV0035`) is what counts.
- IDEs use their own Roslyn and may flag contract syntax as errors. The `dotnet build` output is the reference.
- Contract keywords are contextual: a visible method named `assert`, `assume` or `reveal` wins over the statement (warning `FV0048`).
