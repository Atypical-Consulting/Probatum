---
title: 8. Exceptions and unverified callers
description: Declare the exceptions a method can throw with throws and otherwise, handle them in verified code, and protect the library from callers that are not verified.
sidebar:
  order: 8
---

**Goal:** a check-out operation that refuses cleanly when no copy is left, and a program, not verified, that uses the library safely.

## Declare an exception

`Lend` requires an available copy, so a caller must check first. At the desk, it is more convenient to try, and get an exception when no copy is left. Add `Checkout` at the end of the `Title` class:

```csharp
    public void Checkout(int member)
        requires member > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures OnLoan == old(OnLoan) + 1
        ensures Borrowers == old(Borrowers) + [member]
        throws InvalidOperationException ensures Borrowers == old(Borrowers)
    {
        if (Available == 0)
            throw new InvalidOperationException();
        Lend(member);
    }
```

A verified method can only throw the exceptions it declares. Two clauses declare them:

- `requires P otherwise E`: verified callers must still prove `P`, and the compiler also generates a run-time guard that throws `E` when `P` is false. Member ids start at 1.
- `throws E ensures Q`: the method may throw `E`, and when it does, `Q` holds. Here, a refused check-out leaves the borrowers unchanged.

The `ensures` clauses without `throws` apply only to a normal return.

## Handle it in verified code

Create `Desk.cs`:

```csharp
namespace Lending;

public static class Desk
{
    public static bool TryCheckout(Title title, int member)
        requires member > 0
        modifies title
        ensures result ==> title.Borrowers == old(title.Borrowers) + [member]
        ensures !result ==> title.Borrowers == old(title.Borrowers)
    {
        try
        {
            title.Checkout(member);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
```

The build succeeds. In the `catch` block, the verifier assumes the exceptional postcondition of `Checkout`, which proves the second `ensures`. (The `CS8509` warning of lesson 7 is still there; it is not repeated below.)

## Break it

Catch the wrong exception:

```csharp
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
```

```
Desk.cs(13,13): error FV0037: 'System.InvalidOperationException' might be thrown and is not declared (possible counterexample: member = 1324)
```

`FV0037` is `UndeclaredException`, reported at the call. `InvalidOperationException` is no longer caught, so it would leave `TryCheckout`, which does not declare it. An undeclared exception would void every postcondition of the caller, so there is no way to let it pass silently: catch it, or declare it with `throws`. Put `InvalidOperationException` back.

## Call it from unverified code

Replace `Program.cs`. `Main` stands for code that has no contracts and is not verified:

```csharp
namespace Lending;

[NotVerified]
public static class Program
{
    public static void Main()
    {
        var title = new Title(1);
        title.Checkout(1);
        Console.WriteLine($"Member 1 borrowed the only copy, {title.Available} left");

        try
        {
            title.Checkout(2);
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine("Member 2 is refused: no copy left");
        }

        try
        {
            title.Checkout(0);
        }
        catch (ArgumentOutOfRangeException)
        {
            Console.WriteLine("Member 0 is refused: not a member id");
        }

        title.Lend(3);
        Console.WriteLine($"Member 3 got a copy anyway, {title.Available} left");
    }
}
```

```bash
dotnet run
```

```
Member 1 borrowed the only copy, 0 left
Member 2 is refused: no copy left
Member 0 is refused: not a member id
Member 3 got a copy anyway, -1 left
```

The first three lines are what the contracts promise. `Checkout(0)` was stopped by the guard that `otherwise` generated, before the body ran.

The last line is a broken invariant: `-1` copies available. `Main` is not verified, so nothing proved the precondition of `Lend`, and a `requires` without `otherwise` is not checked at run time. Contracts and ghost code are erased by the compiler; only the `otherwise` guards remain.

## Protect the public API

A method that unverified code can call should guard its precondition. Add `otherwise` to `Lend`:

```csharp
    public void Lend(int member)
        requires Available > 0 otherwise InvalidOperationException
```

and handle the exception in `Main`:

```csharp
        try
        {
            title.Lend(3);
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine($"Member 3 is refused by the guard of Lend, {title.Available} left");
        }
```

The verified callers of `Lend` (`Checkout`, `Shelf`, `Visit`) are unchanged: they still prove the precondition, and the guard never fires for them. Run again:

```
Member 1 borrowed the only copy, 0 left
Member 2 is refused: no copy left
Member 0 is refused: not a member id
Member 3 is refused by the guard of Lend, 0 left
```

The precondition of `Return`, `member in Borrowers`, cannot have a guard: it reads ghost state, which does not exist at run time (`FV0022` if you try). Only verified callers can be held to it.

## What you learned

- A verified method declares its exceptions, with `otherwise` or `throws` (`FV0037` otherwise).
- `throws E ensures Q` says what holds when `E` is thrown, and a `catch` can rely on it.
- Unverified code is held to nothing: only `otherwise` guards protect an object from it.
- Put `otherwise` on the preconditions of every public member that unverified code can call.

More: [Exceptions and nullability](/Probatum/language/exceptions-and-nullability/) and [Libraries and assemblies](/Probatum/language/boundaries/).

## Where to go next

You have built a small program that the compiler proves, and used every main construct of the language on the way. From here:

- [The language](/Probatum/language/syntax/) section describes each construct in full.
- [Reading a failed proof](/Probatum/guides/reading-errors/) collects the methods you used to read errors.
- [Adopting Probatum](/Probatum/guides/adopting/) shows how to introduce contracts in an existing project.
- [Known limits](/Probatum/reference/limits/) lists what version 1 does not support yet.
