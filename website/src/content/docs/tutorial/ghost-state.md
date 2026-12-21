---
title: 5. Ghost state
description: Record who holds each copy in a ghost multiset that exists only for the proof, help the solver with an assertion, and catch a book returned twice.
sidebar:
  order: 5
---

**Goal:** know who borrowed each copy, so that only a member who holds a copy can return it, without storing anything more at run time.

The program does not need the list of borrowers: it only counts copies. The **specification** needs it. State that only the proof needs is **ghost** state: it is checked by the verifier and erased by the compiler.

## Add the ghost state

Replace `Title.cs`:

```csharp
namespace Lending;

public sealed class Title
{
    private readonly int _copies;
    private int _onLoan;

    public ghost multiset<int> Borrowers;

    invariant 0 <= _onLoan && _onLoan <= _copies;
    invariant Borrowers.Count == _onLoan;

    public pure int Copies => _copies;
    public pure int OnLoan => _onLoan;
    public pure int Available => _copies - _onLoan;

    public Title(int copies)
        requires copies > 0
        ensures Copies == copies && OnLoan == 0
        ensures Borrowers == []
    {
        _copies = copies;
        Borrowers = [];
    }

    public void Lend(int member)
        requires Available > 0
        modifies this
        ensures OnLoan == old(OnLoan) + 1
        ensures Copies == old(Copies)
        ensures Borrowers == old(Borrowers) + [member]
    {
        _onLoan++;
        Borrowers = Borrowers + [member];
    }

    public void Return(int member)
        requires member in Borrowers
        modifies this
        ensures OnLoan == old(OnLoan) - 1
        ensures Copies == old(Copies)
        ensures Borrowers == old(Borrowers) - [member]
    {
        _onLoan--;
        Borrowers = Borrowers - [member];
    }
}
```

What changed:

- `Borrowers` is a ghost field of type `multiset<int>`: the ids of the members who hold a copy, with one entry per copy. A multiset is a set that counts repetitions, so a member who borrows two copies appears twice. `[member]` is a multiset with one element, and `+` and `-` add and remove elements.
- The second invariant ties the ghost state to the real state: there are as many borrowers as copies on loan.
- `Lend` and `Return` take the id of the member. `Return` now requires that this member holds a copy, which implies that a copy is on loan.
- The field is public, so contracts of public methods can use it. Being ghost, it cannot be used by compiled code.

`Lend` takes a member now, so update `Shelf.cs`:

```csharp
namespace Lending;

public static class Shelf
{
    public static void LendBoth(Title a, Title b, int member)
        requires a != b && a.Available > 0 && b.Available > 0
        modifies a, b
        ensures a.OnLoan == old(a.OnLoan) + 1
    {
        a.Lend(member);
        b.Lend(member);
    }
}
```

## Build

```
Title.cs(37,17): error FV0011: The invariant of 'Lending.Title' might not hold on exit (possible counterexample: member = 0)
```

The code is right, but the proof does not go through. The invariant `Borrowers.Count == _onLoan` needs the fact that removing one occurrence of `member` lowers the count by one, and the solver does not find it on its own. The counterexample only gives a value of `member`: it is a state the solver could not exclude, not a bug.

## Help the solver

Add an assertion at the end of `Return`:

```csharp
    {
        _onLoan--;
        Borrowers = Borrowers - [member];
        assert Borrowers + [member] == old(Borrowers);
    }
```

`assert P;` asks the verifier to prove `P` at this point, then lets it use `P` afterwards. This one says that putting the member back gives the multiset on entry. The solver proves it, and from it, that the count went down by one. The build succeeds.

An `assert` costs nothing at run time: like all ghost code, it is erased.

## Use it

Add `Visit.cs`, a morning at the library:

```csharp
namespace Lending;

public static class Visit
{
    public static Title Morning(int alice, int bob)
        ensures result.Borrowers == [bob]
        ensures result.Available == 1
    {
        var title = new Title(2);
        title.Lend(alice);
        title.Lend(bob);
        title.Return(alice);
        return title;
    }
}
```

The build succeeds: from the contracts of the constructor, `Lend` and `Return`, the verifier computes the borrowers step by step, even when `alice` and `bob` are the same member.

## Break it

Return Alice's copy twice:

```csharp
        title.Return(alice);
        title.Return(alice);
```

```
Visit.cs(13,9): error FV0001: The precondition of 'Lending.Title.Return(int)' might not hold here (possible counterexample: alice = -2147467705, bob = -2147467706)
Visit.cs(6,17): error FV0002: This postcondition might not hold when 'Lending.Visit.Morning(int, int)' returns (possible counterexample: alice = -2147467706, bob = -2147467706)
```

## Read the errors

The two counterexamples describe two different situations:

- In the first, `alice` and `bob` are different. After the first return, `Borrowers` is `[bob]`, Alice holds nothing, and the second `Return(alice)` breaks `requires member in Borrowers`.
- In the second, `alice` and `bob` are the same member, who borrowed two copies. Both returns are allowed, but then nobody holds a copy and `Borrowers` is empty, not `[bob]`.

The compiled program never stores who holds a copy, yet the verifier catches a book returned by someone who does not have it. Remove the second `Return(alice);`.

## What you learned

- Ghost fields hold state that only the specification needs; they are erased by the compiler.
- An invariant can link ghost state to real state.
- When a correct proof does not go through, an `assert` can give the solver the missing step.
- `multiset`, `seq`, `set` and `map` are the usual types of ghost state.

More: [Pure functions and ghost code](/Probatum/language/pure-and-ghost/#ghost) and [Specification types](/Probatum/language/specification-types/#mathematical-types).

**Next:** [6. Pure functions and lemmas](/Probatum/tutorial/lemmas/)
