---
title: async and await
description: The contract of a method that returns a task describes the awaited value. Other code can run at each await, so only the local values and the read-only fields are kept.
sidebar:
  order: 12
---

The contract of a method that returns a `Task`, a `Task<T>`, a `ValueTask` or a `ValueTask<T>` describes the **end of the task**. `result` is the value that `await` gives, of type `T`. The `ensures` clauses hold when the task ends, and a `throws` clause declares an exception that `await` throws again.

```csharp
public interface IPrices
{
    Task<decimal> GetPrice(int product)
        requires product > 0
        ensures 0 <= result && result <= 1000;
}

public async Task<decimal> Total(int product, int quantity)
    requires product > 0 && 0 <= quantity && quantity <= 100
    ensures 0 <= result && result <= 100000
{
    decimal price = await _prices.GetPrice(product);
    return price * quantity;
}
```

## What is known after an await

Other code can run during an `await`, and it can change any object.

- The local variables, the values already read, the `readonly` fields and the lengths of the arrays are kept.
- Nothing is known of the other fields and of the elements of the arrays, even for an object that the member has created. The class invariants are unknown too. A test, or an explicit `assume`, gives the information back.
- An `ensures` of the callee about `result` is kept. An `ensures` about an object held at the end of the task, and can be false when the caller continues.

```csharp
public async Task Take(Stock stock)
    requires stock.Count > 0
    modifies stock
{
    await Log();
    assert stock.Count > 0;      // error FV0004: other code can have taken the last one
    if (stock.Count > 0)
        stock.Count--;           // proved: nothing runs between the test and the write
}
```

This is the usual bug of asynchronous code: a condition is checked, then an `await` makes it stale.

## Rules

- The operand of `await` is directly a call of a method with a contract, with or without `ConfigureAwait`. A task that is stored, passed as an argument or forgotten is refused (`FV0049`).
- A verified method that returns a task is `async`. `Task F() => G();` is refused, and so is `async void`.
- The class invariants that the member relies on must hold at each `await` (`FV0012`), because the other code sees the objects.
- `await` is refused in a `foreach` over an array or a collection, which the other code can change. Use a `for` loop.
- The `otherwise` guard of an `async` method is a part of its body: the exception is in the task.

The verifier assumes that the other code only runs during the awaits. Two threads that change the same object at the same time are [out of scope](/Probatum/reference/limits/).
