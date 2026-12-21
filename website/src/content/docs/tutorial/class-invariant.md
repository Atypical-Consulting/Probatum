---
title: 4. A class with an invariant
description: Model a book title with copies on loan, protect its state with a class invariant, describe changes with modifies and old, and meet aliasing.
sidebar:
  order: 4
---

**Goal:** a `Title` object that tracks how many copies of a book exist and how many are on loan, and that can never lend a copy it does not have.

## Write the class

Create `Title.cs`:

```csharp
namespace Lending;

public sealed class Title
{
    private readonly int _copies;
    private int _onLoan;

    invariant 0 <= _onLoan && _onLoan <= _copies;

    public pure int Copies => _copies;
    public pure int OnLoan => _onLoan;
    public pure int Available => _copies - _onLoan;

    public Title(int copies)
        requires copies > 0
        ensures Copies == copies && OnLoan == 0
    {
        _copies = copies;
    }

    public void Lend()
        requires Available > 0
        modifies this
        ensures OnLoan == old(OnLoan) + 1
        ensures Copies == old(Copies)
    {
        _onLoan++;
    }

    public void Return()
        requires OnLoan > 0
        modifies this
        ensures OnLoan == old(OnLoan) - 1
        ensures Copies == old(Copies)
    {
        _onLoan--;
    }
}
```

New pieces:

- `invariant` declares a **class invariant**: a property of every `Title`, as seen from outside. The constructor must establish it; every public method may assume it on entry and must restore it on exit.
- `pure` properties have no side effect, so contracts can call them. The contracts of public methods use `Copies`, `OnLoan` and `Available`, not the private fields: a caller must be able to read the contract it has to satisfy.
- `modifies this` says that the method may change this object, and nothing else.
- `old(OnLoan)` is the value of `OnLoan` on entry to the method.

The build succeeds. Note that `_copies - _onLoan` in `Available` is not reported as an overflow: the invariant bounds both fields.

## Break the invariant

Delete the precondition of `Return`:

```csharp
    public void Return()
        modifies this
        ensures OnLoan == old(OnLoan) - 1
        ensures Copies == old(Copies)
    {
        _onLoan--;
    }
```

```
Title.cs(30,17): error FV0011: The invariant of 'Lending.Title' might not hold on exit
```

`FV0011` is `InvariantMightNotHoldOnExit`, reported on the signature of the method that breaks it, here `Return`. Without the precondition, `Return` can be called when no copy is on loan, and `_onLoan` becomes `-1`.

This error comes without a counterexample. Some errors have none; [Reading a failed proof](/Probatum/guides/reading-errors/#counterexamples) explains why. Reason about it the same way: which call makes the invariant false on exit?

Put `requires OnLoan > 0` back.

## A caller with two titles

Create `Shelf.cs`, which lends one copy of each of two titles:

```csharp
namespace Lending;

public static class Shelf
{
    public static void LendBoth(Title a, Title b)
        requires a.Available > 0 && b.Available > 0
        modifies a, b
        ensures a.OnLoan == old(a.OnLoan) + 1
    {
        a.Lend();
        b.Lend();
    }
}
```

It looks right, and it is wrong:

```
Shelf.cs(11,9): error FV0001: The precondition of 'Lending.Title.Lend()' might not hold here
Shelf.cs(8,17): error FV0002: This postcondition might not hold when 'Lending.Shelf.LendBoth(Lending.Title, Lending.Title)' returns
```

## Read the errors

Nothing says that `a` and `b` are different objects. Call `LendBoth(t, t)` on a title with one available copy:

- the precondition holds: `t.Available > 0`, twice;
- `a.Lend()` lends the last copy, so `b.Available` is now 0, and `b.Lend()` breaks its precondition (line 11);
- if there were two copies, both calls would succeed, and `a.OnLoan` would grow by 2, not 1 (line 8).

`a` and `b` are **aliases**. The verifier considers every possible aliasing between objects, which is exactly the kind of case a test tends to miss.

## Fix it

State that the two titles are different:

```csharp
        requires a != b && a.Available > 0 && b.Available > 0
```

The build succeeds. The verifier knows that `b.Lend()` changes only `b`, from its `modifies this`, so `a` keeps the state that `a.Lend()` gave it.

## What you learned

- A class invariant is established by the constructor and preserved by every public method (`FV0011` otherwise).
- Public contracts talk about public `pure` members.
- `modifies` says what a method may change; `old` refers to the state on entry.
- Two parameters can be the same object unless a precondition says otherwise.

More: [Class invariants](/Probatum/language/class-invariants/) and [Frames](/Probatum/language/frames/).

**Next:** [5. Ghost state](/Probatum/tutorial/ghost-state/)
