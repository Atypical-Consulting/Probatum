---
title: Specification expressions and types
description: Implication and equivalence, quantifiers and triggers, sum, count, min and max, the mathematical types seq, set, multiset and map, and subset types.
sidebar:
  order: 9
---

Contracts are C# expressions, extended with operators, quantifiers and mathematical types that only exist for the specification.

## New operators

| Operator | Meaning | Precedence | Where |
| --- | --- | --- | --- |
| `A ==> B` | implication (if A then B) | the lowest, right associative | contracts, ghost code |
| `A <==> B` | equivalence | just above `==>` | contracts, ghost code |
| `x in S` | membership in a seq, a set, a multiset, or the keys of a map | like `==` | contracts, ghost code |

So `k != i && k != j ==> a[k] == old(a[k])` reads "if k is different from i and from j, then...".

```csharp
public static pure bool IsPositive(int x)
    ensures result <==> x > 0
    => x > 0;
```

## Quantifiers

```csharp
forall k in 0..a.Length => a[k] <= result                // bounded
exists k in 0..a.Length => a[k] == result
forall i in 0..n, j in 0..n => i < j ==> a[i] <= a[j]    // several variables
forall x in s => x > 0                                   // over a ghost collection
forall integer x => Twice(x) - x == x                    // unbounded, typed
```

- Ranges `a..b` are **half-open**, like C# ranges: `0..n` covers 0 to n - 1.
- In the range of a quantifier, `..` has the lowest precedence: `0..n + 1` means `0..(n + 1)`. In C#, the same text means `(0..n) + 1`, which makes no sense; everywhere else (for example `a[..n]`), the precedence of C# applies.
- Between two values of the same type parameter `T`, `==` and `!=` are allowed in ghost context: it is mathematical equality.
- The body after `=>` extends as far as possible.
- A **bounded** quantifier is compilable (translated to a loop) and can appear in the body of a `pure` function. An unbounded quantifier is ghost only (`FV0023`, `QuantifierNotCompilable`).

```csharp
public static pure bool IsSorted(int[] a)
    reads a
    => forall i in 0..a.Length, j in 0..a.Length => i < j ==> a[i] <= a[j];

public static int Max(int[] a)
    requires a.Length > 0
    ensures forall k in 0..a.Length => a[k] <= result
    ensures exists k in 0..a.Length => a[k] == result
{
    int m = a[0];
    for (int i = 1; i < a.Length; i++)
        invariant 1 <= i && i <= a.Length
        invariant forall k in 0..i => a[k] <= m
        invariant exists k in 0..i => a[k] == m
    {
        if (a[i] > m) m = a[i];
    }
    return m;
}
```

```csharp
public static bool NotCompilable()
    => forall integer x => x * x >= 0;   // error FV0023
```

### Well-formedness

The body of a quantifier must be well formed for every value of the range:

```csharp
public static void IllFormed(int[] a)
    requires forall k in 0..a.Length + 1 => a[k] >= 0   // error FV0024: The index might be out of range
{ }
```

### Triggers

The solver instantiates a `forall` when it meets a term that matches its **trigger**. The verifier chooses triggers automatically; you can impose them in brackets:

```csharp
public static pure integer Twice(integer x) => 2 * x;

public static void Triggers()
{
    assert forall integer x [trigger Twice(x)] => Twice(x) - x == x;
    assert Twice(21) == 42;
}
```

When no trigger is possible (pure arithmetic), the verifier emits the warning `FV0047` (`NoTriggerFound`): the proof may become slow or unstable.

```csharp
assert forall integer x => x + 0 == x;   // warning FV0047
```

## Comprehensions: sum, count, min, max

Comprehensions compute a value over a range, with the same form as quantifiers:

| Form | Result | Type |
| --- | --- | --- |
| `sum k in 0..n => e` | sum of the `e` | `integer` (never overflows) |
| `count k in 0..n => P` | number of `k` for which `P` is true | `integer` |
| `min k in 0..n => e` | smallest value of `e` | type of `e` |
| `max k in 0..n => e` | largest value of `e` | type of `e` |

```csharp
public static integer Sum(int[] a)
    ensures result == sum k in 0..a.Length => a[k]
{
    integer s = 0;
    for (int i = 0; i < a.Length; i++)
        invariant 0 <= i && i <= a.Length
        invariant s == sum k in 0..i => a[k]
    {
        s += a[i];
    }
    return s;
}

public static int CountZeros(int[] a)
    ensures result == count k in 0..a.Length => a[k] == 0
{
    int c = 0;
    for (int i = 0; i < a.Length; i++)
        invariant 0 <= i && i <= a.Length
        invariant c == count k in 0..i => a[k] == 0
        invariant c <= i
    {
        if (a[i] == 0) c++;
    }
    return c;
}
```

- `sum` and `count` are 0 on an empty range.
- `min` and `max` require a non-empty range, which must be proved (`FV0026`, `EmptyRangeInMinMax`).
- The verifier provides splitting axioms, for example "the sum over `0..i+1` is the sum over `0..i` plus the term `i`", so that invariants like the ones above are proved without a lemma.

## Mathematical types

| Type | Value | Operations |
| --- | --- | --- |
| `integer` | unbounded integer (compiled as `BigInteger`) | arithmetic without overflow |
| `seq<T>` | immutable sequence | `s.Length`, `s[i]`, `s[i..j]`, `s + t`, `x in s` |
| `set<T>` | finite set | `+` union, `*` intersection, `-` difference, `<=` inclusion, `x in s` |
| `multiset<T>` | set with multiplicities | `m[x]` multiplicity, `m.Count`, the same operators as `set` |
| `map<K,V>` | finite map | `m[k]`, `k in m`, `m with { [k] = v }` |

Literal values use the collection expressions of C#, typed by their target: `ghost set<int> a = [1, 2, 3];`. Every access is checked: a `seq` index must be in range (`FV0024`, `IndexOutOfRange`), a `map` key must be present (`FV0025`, `KeyNotInMap`).

```csharp
public static void Collections()
{
    ghost seq<int> s = [1, 2, 3];
    ghost seq<int> t = s + [4];
    assert t.Length == 4;
    assert t[3] == 4;
    assert t[1..3] == [2, 3];
    assert 2 in s;

    ghost set<int> a = [1, 2, 3];
    ghost set<int> b = [3, 4];
    assert a + b == [1, 2, 3, 4];
    assert a * b == [3];
    assert a - b == [1, 2];
    assert [1, 2] <= a;
    assert !(4 in a);

    ghost multiset<int> m = [1, 1, 2];
    assert m[1] == 2;
    assert m.Count == 3;

    ghost map<string, int> d = [];
    d = d with { ["a"] = 1 };
    assert "a" in d;
    assert d["a"] == 1;
}
```

### From code to models

- `a[..]` on an array gives, in ghost context, the `seq` of its content. `a[..n]` gives the first n elements.
- `multiset(s)` converts a sequence to a multiset. It is the standard way to say "same content, different order":

```csharp
public static void SwapFirstLast(int[] a)
    requires a.Length > 0
    modifies a
    ensures multiset(a[..]) == old(multiset(a[..]))
{
    (a[0], a[a.Length - 1]) = (a[a.Length - 1], a[0]);
}
```

## Subset types

A subset type restricts an existing type with a predicate. It is declared at namespace level:

```csharp
type Nat = int n where n >= 0;
type Percent = int p where 0 <= p && p <= 100;
```

- A value of `Nat` can be used wherever an `int` is expected, and its constraint is known without `requires`.
- Each assignment, argument or return to a `Nat` must prove the constraint (`FV0033`, `SubsetConstraintViolation`).
- The type must be inhabited: the verifier looks for a witness, by default 0 or the default value of the base type (`FV0034`, `SubsetTypeMayBeEmpty` otherwise).
- At run time, `Nat` is a plain `int`: no cost.

```csharp
public static class SubsetTypes
{
    public static Nat Half(Nat n) => n / 2;

    public static Nat Pred(Nat n) => n - 1;   // error FV0033 (possible counterexample: n = 0)

    public static Nat PredOk(Nat n)
        requires n > 0
        => n - 1;

    public static Percent Clamp(int x) => x < 0 ? 0 : x > 100 ? 100 : x;

    public static int ToInt(Nat n) => n;

    public static void Known(Nat n)
    {
        assert n >= 0;
    }
}
```

```csharp
type Never = int x where x != x;   // error FV0034: No witness was found for 'Never'
```

In v1, the witness is searched among the default value, 0, ±1, the constants of the condition (and their neighbours ±1 and opposites) and, for `string`, `null`, `""` and `"a"`. There is no syntax yet to give an explicit witness.
