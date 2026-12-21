---
title: Class invariants
description: Class invariants and owned fields, how they are checked, and how they translate to dynamic frames.
sidebar:
  order: 4
---

A class invariant states a property that is true of every object of the class, as seen from outside. With `owned` fields, it gives a concise way to specify a class whose state is private. The approach is inspired by Spec#.

## invariant

A member `invariant P;` declares the invariant. Several `invariant` members are combined with "and".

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

The client only sees the public contract:

```csharp
public static class StackClient
{
    public static void Use()
    {
        var s = new BoundedStack(2);
        s.Push(1);
        s.Push(2);
        assert s.Count == 2;
        int top = s.Pop();
        assert top == 2;
    }
}
```

A third `Push` on a stack of capacity 2 would fail with `FV0001`: the precondition `Count < Capacity` does not hold.

## The rules

- The constructor must establish the invariant.
- Each public method may assume it on entry and must restore it on exit (`FV0011`, `InvariantMightNotHoldOnExit`, reported on the signature of the method).
- During a method, the invariant is **suspended**: it may be temporarily false.
- A public call on `this` while the invariant is broken is forbidden (`FV0012`, `InvariantMightNotHoldAtCall`). This is what protects against reentrance.
- The invariant can call `pure` functions that are private or static. A public `pure` member of the instance requires the invariant itself, so calling it from the invariant fails with `FV0012`.

```csharp
public void Corrupt()          // error FV0011: the invariant might not hold on exit
    modifies this
{
    count = -1;
}

public void Reentrant()
    requires Count < Capacity
    modifies this
{
    count = -1;
    Push(0);                   // error FV0012: the invariant might not hold at this call
    count = 0;
}
```

Private methods do not inherit the invariant: they declare what they need.

## owned

An `owned` field designates an object that belongs to `this`: its internal representation.

- `modifies this` also covers the owned objects;
- the invariant can talk about their content;
- an owned object must not escape, for example by being returned or stored elsewhere (`FV0013`, `OwnedObjectEscapes`).

```csharp
public int[] Leak() => items;   // error FV0013: The owned object 'items' escapes from its owner
```

## What it translates to

This methodology is **syntactic sugar** over [dynamic frames](/Probatum/language/frames/#dynamic-frames): the verifier has only one encoding of the heap. The translation is:

| Written | Generated |
| --- | --- |
| `invariant P;` | a conjunct `P` in a ghost predicate `Valid()` |
| `owned` field | the object and its `Repr` added to the ghost `Repr` of `this` |
| public instance method | implicit `requires Valid()` and `ensures Valid()` |
| constructor | implicit `ensures Valid() && fresh(Repr)` |
| `modifies this` | `modifies Repr` |

The advantage of this methodology is concision: the client only writes contracts about public properties. Its limit is rigidity: shared or cyclic structures (graphs, doubly linked lists) are hard to express with it. For those, write the dynamic frames explicitly.

## Across assemblies

A client in another assembly knows that the invariant exists and holds, not what it says: the condition of an invariant is not exported. Expose what clients need through public `pure` members and `ensures` clauses. See [Contracts across assemblies](/Probatum/language/boundaries/#contracts-across-assemblies).

## Known limits

- Two objects with an invariant: nothing says that their `owned` objects are distinct. If a method depends on it, write it with dynamic frames.
- A class with an invariant that implements an interface gets `FV0005` (`OverridePreconditionTooStrong`) if the interface does not require the invariant.

See [Known limits](/Probatum/reference/limits/).
