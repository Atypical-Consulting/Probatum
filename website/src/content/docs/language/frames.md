---
title: "Frames: modifies and reads"
description: What a method may change and a function may read, fresh and unchanged, aliasing, and dynamic frames with Repr, Valid and Model.
sidebar:
  order: 5
---

The verifier knows a called method only by its contract. It must therefore know what the method can touch: its **frame**.

| Clause | Meaning | Diagnostic |
| --- | --- | --- |
| `modifies S` | the method may write to the objects of `S`; everything else is unchanged | `FV0016` `ModifiesViolation` |
| `reads S` | a pure function only reads the objects of `S` | `FV0017` `ReadsViolation` |
| `fresh(e)` | `e` (an object or a set of objects) was allocated during the call | none |
| `unchanged(e)` | the fields of `e` have not changed since entry | none |

`S` can be an object (`this`, `c`, an array `a`), a [span](#spans), a list of objects, or a ghost expression of type `set<object>`. A method without `modifies` modifies nothing that already exists.

## modifies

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

public static class Frames
{
    public static void Set(Cell c, int v)
        modifies c
        ensures c.Value == v
    {
        c.Value = v;
    }

    public static void SetOther(Cell c, Cell d)
        modifies c
    {
        d.Value = 0;   // error FV0016: This write might be outside of the 'modifies' clause
    }
}
```

## Aliasing

Because `Set` only modifies `c`, a caller knows that every other object is intact:

```csharp
public static void Preserve(Cell c, Cell d)
    requires c != d
    modifies c
    ensures d.Value == old(d.Value)
{
    Set(c, 5);   // Set only modifies c, so d is intact
}
```

Without `requires c != d`, the same postcondition fails: `d` may be an **alias** of `c`. This is the core of reasoning about the heap.

```csharp
public static void Alias(Cell c, Cell d)
    modifies c
    ensures d.Value == old(d.Value)   // error FV0002
{
    Set(c, 5);
}
```

## Spans

`Span<T>` and `ReadOnlySpan<T>` are windows on an array. In a frame, a span stands for **its elements**: the other elements of the array are unchanged.

```csharp
public static void Fill(Span<int> target, int value)
    modifies target
    ensures forall i in 0..target.Length => target[i] == value
{
    for (int i = 0; i < target.Length; i++)
        invariant 0 <= i && i <= target.Length
        invariant forall j in 0..i => target[j] == value
    {
        target[i] = value;
    }
}

public static void Halves(int[] a)
    requires a.Length == 10
    modifies a
    ensures forall i in 0..5 => a[i] == 1
    ensures forall i in 5..10 => a[i] == 2
{
    Fill(a.AsSpan(0, 5), 1);
    Fill(a.AsSpan(5), 2);   // the first five elements are unchanged
}
```

- `s[i]`, `s[^i]`, `s[i..j]`, `Slice`, `AsSpan` and `new Span<T>(a, i, n)` must stay in the bounds (`FV0024`). `Clear`, `Fill`, `CopyTo` and `ToArray` have a contract.
- In a contract, `s[i..j]` is a `seq<T>`, as for an array. A part in a frame is written `modifies s.Slice(0, n)`.
- Two spans can be windows on the same elements: a write in one forgets the other one, unless the two parts are proved disjoint.
- A pure function that reads the elements needs `reads s`.
- The content of `stackalloc int[n]` is unknown, because `[SkipLocalsInit]` leaves it undefined. Call `Clear` first.
- `foreach` works on a span, and forbids the writes in its array.

## Fresh objects

An object allocated during the method (by `new`, or by a call that guarantees `fresh(result)`) is not an alias of any object that existed before. The method can write to it freely, without `modifies`.

```csharp
public static Cell Make(int v)
    ensures fresh(result)
    ensures result.Value == v
    => new Cell(v);

public static void UseFresh(Cell c)
{
    int before = c.Value;
    Cell n = Make(1);
    n.Value = 2;
    assert n != c;
    assert c.Value == before;
}
```

`ensures fresh(result)` on a method that returns its argument fails with `FV0002`.

## unchanged

```csharp
public static int Read(Cell c)
    ensures unchanged(c)
    ensures result == c.Value
    => c.Value;
```

## reads

A pure function declares what it reads. Reading outside of it is `FV0017`:

```csharp
public static pure int Get(Cell c)
    reads c
    => c.Value;

public static pure int GetBad(Cell c, Cell d)
    reads c
    => d.Value;   // error FV0017: This read might be outside of the 'reads' clause
```

An instance pure member reads `this` implicitly. See [Pure functions](/Probatum/language/pure-and-ghost/#pure).

## Dynamic frames

For structures made of several objects, nothing is implicit: the class exposes three ghost elements that its contracts manipulate explicitly. The approach is inspired by Dafny, and it is the only encoding of the heap in the verifier ([class invariants](/Probatum/language/class-invariants/) translate to it).

| Element | Role |
| --- | --- |
| `ghost set<object> Repr` | the objects that make up the structure (its frame) |
| `pure bool Valid()` | the invariant, as a predicate |
| `ghost seq<int> Model` | the abstraction function: what the structure represents |

```csharp
public class IntList
{
    private int[] data;
    private int size;

    public ghost set<object> Repr;
    public ghost seq<int> Model;

    public pure bool Valid()
        reads this, Repr
        => this in Repr && data in Repr
           && 0 <= size && size <= data.Length
           && Model == data[..size];

    public IntList()
        ensures Valid() && fresh(Repr)
        ensures Model == []
    {
        data = new int[4];
        size = 0;
        Repr = [this, data];
        Model = [];
    }

    public void Add(int x)
        requires Valid() && Model.Length < 1_000_000
        modifies Repr
        ensures Valid() && fresh(Repr - old(Repr))
        ensures Model == old(Model) + [x]
    {
        if (size == data.Length)
        {
            var bigger = new int[data.Length * 2 + 1];
            for (int i = 0; i < size; i++)
                invariant 0 <= i && i <= size
                invariant bigger[..i] == data[..i]
                modifies bigger
            {
                bigger[i] = data[i];
            }
            data = bigger;
            Repr = Repr + [bigger];
        }
        data[size] = x;
        size++;
        Model = Model + [x];
    }

    public pure int Get(int i)
        requires Valid() && 0 <= i && i < Model.Length
        reads Repr
        ensures result == Model[i]
        => data[i];
}
```

The complete pattern:

- each public method requires `Valid()` and restores it;
- `modifies Repr` says "I only touch my representation";
- `fresh(Repr - old(Repr))` guarantees that the objects added to the frame are new, so not shared with the client;
- the client only reasons about `Model`:

```csharp
public static void Use()
{
    var l = new IntList();
    l.Add(1);
    l.Add(2);
    assert l.Model == [1, 2];
    assert l.Get(1) == 2;
}
```

A client that calls `l.Add(1)` on a list it knows nothing about fails with `FV0001`: `Valid()` is not guaranteed.

### The modifies clause of a loop

In the body of `Add`, the copy loop declares `modifies bigger`. Without this clause, the loop would inherit the `modifies Repr` of the method and forget the content of `data`, which would make `Valid()` fail. By default, a loop may modify what its method may modify, so the verifier "forgets" the content of all of it across the loop, except what the invariant says. A loop `modifies` clause matters when a method changes only part of its frame in the loop.

The advantage of dynamic frames is flexibility: shared structures, cyclic structures, iterators. The price is verbosity.
