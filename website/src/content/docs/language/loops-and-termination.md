---
title: Loops and termination
description: Loop invariants on while, for and foreach, the loop modifies clause, decreases measures, mutual recursion and decreases *.
sidebar:
  order: 8
---

The verifier never unrolls a loop. It reasons about a loop through its invariant, and about termination through a measure that decreases.

## Loop clauses

Loop clauses go between the header (`while (...)` or `for (...)`) and the body. There are three:

- `invariant P`: true before each test of the condition;
- `decreases e`: the termination measure, inferred in simple cases such as `n - i`;
- `modifies S`: what the loop may modify. By default, it is the `modifies` of the method.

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
```

## How a loop is verified

The loop is verified in three steps, without ever unrolling it:

1. The invariant must be true on entry (`FV0008`, `InvariantMightNotHoldOnEntry`).
2. Starting from an arbitrary state where the invariant and the condition are true, one iteration must preserve the invariant (`FV0009`, `InvariantMightNotBeMaintained`).
3. After the loop, only the invariant and the negation of the condition are known.

```csharp
public static void BadEntry(int n)
    requires n >= 0
{
    int i = 0;
    while (i < n)
        invariant i >= 1              // error FV0008 (possible counterexample: n = 0, i = 0)
    {
        i++;
    }
}

public static void BadMaintained(int n)
    requires n >= 0 && n < 1000
{
    int i = 0;
    while (i < n)
        invariant 0 <= i && i <= n    // error FV0009 (possible counterexample: n = 1, i = 2)
    {
        i += 2;
    }
}
```

:::tip[The most frequent error]
An invariant that is too weak does not make the loop fail. It makes the postcondition that depends on it fail (`FV0002`, `PostconditionMightNotHold`).

```csharp
public static int TooWeak(int n)
    requires n >= 0
    ensures result == n               // error FV0002
{
    int i = 0;
    while (i < n)
        invariant i >= 0              // add: i <= n
    {
        i++;
    }
    return i;
}
```

After the loop, the verifier only knows `i >= 0 && !(i < n)`, which does not give `i == n`.
:::

The loop `modifies` clause matters when a method modifies only part of its frame: without it, the loop "forgets" the content of everything the method can modify. See the example in [Dynamic frames](/Probatum/language/frames/#the-modifies-clause-of-a-loop).

## foreach

`foreach` is accepted on any collection that exposes a `seq` model: an array (`a[..]`), or a type with a ghost `Model` property given by a [`contracts for` block](/Probatum/language/boundaries/#contracts-for) (for example `List<T>`). The clause `ghost index i` declares the number of iterations already done, usable in the invariants.

```csharp
public static integer Sum(int[] a)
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

- In the body, `x == Model[i]` is known.
- After the loop, `i == Model.Length` is known.
- Termination is automatic.
- Modifying the collection during the iteration is forbidden (`FV0010`, `CollectionModifiedDuringIteration`). For arrays, this rule is stricter than C#.

```csharp
public static void ZeroAll(int[] a)
    modifies a
{
    foreach (var x in a)
    {
        a[0] = 0;   // error FV0010
    }
}
```

## Iterators

The contract of a method that returns `IEnumerable<T>` and whose body contains `yield` describes **the sequence of its elements**: `result` is a `seq<T>`, and the `ensures` clauses hold at the end of the iteration. In the ghost code of the body, `result` is what has been yielded so far.

```csharp
public static IEnumerable<int> Range(int start, int count)
    requires 0 <= count && start + count <= int.MaxValue
    ensures result.Length == count
    ensures forall int i in 0..count => result[i] == start + i
{
    for (int k = 0; k < count; k++)
        invariant 0 <= k && k <= count && result.Length == k
        invariant forall int i in 0..k => result[i] == start + i
    {
        yield return start + k;
    }
}

public static void Use()
{
    foreach (int value in Range(5, 3))
        ghost index i
    {
        assert value == 5 + i;
    }
}
```

The iterator and the loop run in turn, and each of them is proved whatever the other one does:

- After a `yield return`, the iterator only knows its local variables, the `readonly` fields and the lengths of the arrays: the loop can have changed the rest.
- Between two elements, the iterator can change the objects that are newer than its call, including the ones it has given. The loop keeps what it knows of the older objects.

Limits (`FV0049`):

- An iterator is called as the collection of a `foreach`. It cannot be stored, passed as an argument or returned.
- It terminates, throws nothing and only writes its own objects: no `decreases *`, `throws` or `modifies` clause.
- `yield return` is refused in a `try`, and in a `foreach` over an array or a collection, which the caller could change. Use a `for` loop.

The `otherwise` guard of an iterator is a part of its body: the exception is thrown when the iteration begins.

## Termination

Every loop and every recursion must terminate, by default. The proof relies on a **measure** `decreases e`: a value bounded from below (an integer that is at least 0, or the size of a datatype) that decreases strictly at each iteration or recursive call.

```csharp
public static pure int SumTo(int n)
    requires 0 <= n && n <= 1000
    decreases n
    ensures 2 * result == n * (n + 1)
    => n == 0 ? 0 : n + SumTo(n - 1);
```

- **Inference.** In simple cases (`i < n` with `i++`, a parameter that decreases), the measure is inferred and the clause can be omitted.
- **Lexicographic order.** `decreases m, n` decreases if `m` decreases, or if `m` is unchanged and `n` decreases. This is what proves Ackermann's function:

  ```csharp
  public static pure integer Ack(integer m, integer n)
      requires m >= 0 && n >= 0
      decreases m, n
      ensures result >= 0
      => m == 0 ? n + 1
       : n == 0 ? Ack(m - 1, 1)
       : Ack(m - 1, Ack(m, n - 1));
  ```

- **Mutual recursion.** Methods that call each other form a group; the measure must decrease at each call inside the group.

  ```csharp
  public static pure bool IsEven(int n)
      requires n >= 0
      decreases n
      => n == 0 || IsOdd(n - 1);

  public static pure bool IsOdd(int n)
      requires n >= 0
      decreases n
      => n != 0 && IsEven(n - 1);
  ```

When the measure does not decrease, or none can be inferred, the error is `FV0014` (`TerminationMightFail`):

```csharp
public static pure int Loop(int n)
    decreases n
    => n <= 0 ? 0 : Loop(n);   // error FV0014: the measure might not decrease at this recursive call

public static void Collatz(integer n)
    requires n >= 1
{
    while (n != 1)             // error FV0014: no measure can be inferred for this loop
    {
        n = n % 2 == 0 ? n / 2 : 3 * n + 1;
    }
}
```

### decreases *

`decreases *` gives up proving termination, for a server or an event loop. A loop `decreases *` is only allowed in a method that is itself declared `decreases *` (`FV0015`, `DecreasesStarNotAllowed` otherwise), and such a method cannot be called from code that must terminate.

```csharp
public static void Server()
    decreases *
{
    while (true)
        decreases *
    {
    }
}
```

A `pure` function must always terminate: `decreases *` is forbidden in it.

For recursion over datatypes, see [structural termination](/Probatum/language/datatypes/#structural-termination).
