# Verified Probatum examples

Every example below builds with `VerifyContracts=true`, `Nullable=enable`, `ImplicitUsings=enable` and, for the datatype, `LangVersion=preview`.

## Class invariant with an owned array

```csharp
public class BoundedStack
{
    private readonly owned int[] items;
    private int count;

    invariant 0 <= count && count <= items.Length;

    public BoundedStack(int capacity)
        requires capacity >= 0
        ensures Count == 0 && Capacity == capacity
    {
        items = new int[capacity];
        count = 0;
    }

    public pure int Count => count;
    public pure int Capacity => items.Length;

    public void Push(int x)
        requires Count < Capacity
        modifies this
        ensures Count == old(Count) + 1
        ensures Peek() == x
    {
        items[count] = x;
        count++;
    }

    public pure int Peek()
        requires Count > 0
        => items[count - 1];

    public int Pop()
        requires Count > 0
        modifies this
        ensures Count == old(Count) - 1
        ensures result == old(Peek())
    {
        count--;
        return items[count];
    }
}
```

`invariant` + `owned` is sugar for dynamic frames: `modifies this` becomes `modifies Repr`, every public method gets `requires Valid()` and `ensures Valid()`. Do not return an `owned` object (`FV0013`); return a copy or a model.

## Dynamic frames: Repr, Valid(), Model

Use this when a class-invariant style is too rigid (shared or growing structures).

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

public static class IntListClient
{
    public static void Use()
    {
        var l = new IntList();
        l.Add(1);
        l.Add(2);
        assert l.Model == [1, 2];
        assert l.Get(1) == 2;
    }
}
```

The pattern: each public method requires `Valid()` and ensures it; `modifies Repr`; `ensures fresh(Repr - old(Repr))` so new parts are not shared with the client; clients reason only about `Model`. The inner loop declares `modifies bigger`, otherwise it would forget the content of `data` and `Valid()` would fail.

## Datatype with exhaustive match and structural recursion

Needs `<LangVersion>preview</LangVersion>` on `net10.0` (the `closed` modifier is C# 15).

```csharp
public closed record Tree
{
    public sealed record Leaf : Tree;
    public sealed record Node(Tree Left, int Value, Tree Right) : Tree;
}

public static class Trees
{
    public static pure integer Size(Tree t)
        ensures result >= 0
        => t switch
        {
            Tree.Leaf => 0,
            Tree.Node(var l, _, var r) => Size(l) + 1 + Size(r),
        };

    public static pure int RootOk(Tree t)
        requires t is Tree.Node
        => t switch
        {
            Tree.Node(_, var v, _) => v,
        };
}
```

- `closed` types are implicitly abstract; subclasses must be nested in the type (`FV0036`).
- A `switch` without `default` must cover every case (`FV0035`); a `requires t is ...` can exclude cases.
- A recursive call on a subterm needs no `decreases`; a call on a rebuilt value is `FV0014`.
- Pure functions over immutable records need no `reads`.

## contracts for a generic collection

```csharp
contracts for System.Collections.Generic.List<T>
{
    public ghost seq<T> Model { get; }

    public List()
        ensures Model == [];

    public int Count { get ensures result == Model.Length; }

    public T this[int index]
    {
        get
            requires 0 <= index && index < Count otherwise ArgumentOutOfRangeException
            ensures result == Model[index];
    }

    public void Add(T item)
        modifies this
        ensures Model == old(Model) + [item];
}

public static class ListClient
{
    public static void Lists()
    {
        var l = new List<int>();
        l.Add(42);
        assert l.Count == 1;
        assert l[0] == 42;
    }
}
```

- Accessor contracts go after `get`/`set`. A `get` is implicitly `pure` unless it has `modifies`; methods must be marked `pure` to be usable in contracts.
- The block may add ghost members (`Model`) that the real type does not have. A ghost `seq` `Model` also enables `foreach` over the type.

## Lemma, calc, assert by, forall statement

```csharp
public static class Sums
{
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

    public static lemma void SumStep(integer n)
        requires n >= 0
        ensures 2 * Sum(n + 1) == (n + 1) * (n + 2)
    {
        calc {
            2 * Sum(n + 1);
            == 2 * (n + 1 + Sum(n));
            == 2 * (n + 1) + 2 * Sum(n);
            == { SumFormula(n); }
               2 * (n + 1) + n * (n + 1);
            == (n + 1) * (n + 2);
        }
    }

    public static void UseAssertBy()
    {
        assert Sum(10) == 55 by { SumFormula(10); }
    }

    public static void AllFormulas(integer n)
        requires n >= 0
    {
        forall k in 0..n + 1 ensures 2 * Sum(k) == k * (k + 1)
        {
            SumFormula(k);
        }
        assert 2 * Sum(n) == n * (n + 1);
    }
}
```

## Interfaces and overrides

```csharp
public interface IShape
{
    pure integer Area()
        ensures result >= 0;
}

public sealed class Square : IShape
{
    public readonly int Side;

    public Square(int side)
        ensures Side == side
    {
        Side = side;
    }

    public pure integer Area() => (integer)Side * Side;
}

public class Base
{
    public virtual int F(int x)
        requires x > 0
        ensures result > 0
        => x;
}

public class Weaker : Base
{
    public override int F(int x)
        requires x > -10
        ensures x > 0 ==> result == x
        => x > 0 ? x : 1;
}
```

An override may weaken `requires` (else `FV0005`) and must keep the inherited `ensures` (else `FV0004`); it cannot grow `modifies`/`reads` or declare new exceptions. `otherwise` guards are not inherited.
