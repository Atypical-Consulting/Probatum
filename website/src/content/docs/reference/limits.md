---
title: Known limits of v1
description: The constructs that version 1 does not support in verified code, and the correct programs it refuses.
sidebar:
  order: 4
---

The verifier prefers to refuse a correct program than to accept a wrong one. This page lists what v1 refuses. Code that needs one of these constructs can live in a `[NotVerified]` member.

## Outside of the scope of v1

These constructs are refused in verified code with `FV0049` (`NotSupportedInVerifiedCode`), and planned for later:

- `await foreach`, `await using` and asynchronous iterators;
- `Memory<T>`, the `ref struct` types of the project, `unsafe`, pointers;
- concurrency (threads, `lock`, `volatile`);
- `dynamic` and reflection;
- modules with refinement, two-state predicates, the "such that" assignment (`:|` of Dafny).

The diagnostic is reported on the signature of the member or on the statement, and the rest of the member is not analyzed.

Generics are supported in v1: a type parameter is opaque, and its interface constraints bring the contracts of the interface.

## Known refusals

| Construct | Behaviour in v1 |
| --- | --- |
| `%` of `double` and `float`, their conversions from and to `decimal` and `integer`, local functions that are recursive, generic or converted to a delegate, interpolated strings with a format, an alignment or a hole of another type than `string`, `bool`, `char`, `decimal` and the integers, events | `FV0049` `NotSupportedInVerifiedCode` |
| a `ref` or `out` argument that is not a local variable or a parameter distinct from the other arguments | `FV0049` |
| a task that is not awaited where it is created, a method that returns a task without `async`, `async void`, `await` in a `foreach` over an array or a collection | `FV0049` `NotSupportedInVerifiedCode` |
| an iterator that is not enumerated where it is called, or that has a `throws`, `modifies` or `decreases *` clause; `yield return` in a `try`, or in a `foreach` over an array or a collection | `FV0049` `NotSupportedInVerifiedCode` |
| user-defined operators on nullable values or on a component of a tuple compared with `==`, nested deconstructions, array covariance | `FV0049` |
| a span over the text of a `string`, a reference to an element of a span (`ref s[0]`), a variable of type `Index` or `Range` | `FV0049` |
| conversion from `object` to `string` or to a value type | `FV0049` |
| conversion to a derived class that can fail | `FV0037` `UndeclaredException`: prove that the `InvalidCastException` cannot happen with `is` |
| `x.Value` on a `T?` without proof | `FV0029` `NullDereference` |
| negative array size | `FV0028` `OverflowPossible` |
| reference type outside of a `#nullable enable` context | treated as non-nullable |
| two objects with an invariant | nothing says that their `owned` objects are distinct: write the method with dynamic frames if it depends on it |
| an interface member with a contract, implemented by a member inherited from a base class that does not implement the interface with the same nullable annotations | `FV0049`: declare the member again, or let the base class implement the interface |
| class with an invariant that implements an interface | `FV0005` `OverridePreconditionTooStrong` if the interface does not require the invariant |
| witness of a subset type | searched among the default value, 0, ±1, the constants of the condition (±1 and opposites) and, for `string`, `null`, `""` and `"a"` |
| generic datatype that contains ever larger instances of itself | `FV0049` |
| a union whose cases can overlap, a generic union or one whose body declares members, the members of a union (`Value`, `Equals`…), a union pattern on a `U?` value, a type marked `[Union]` without a `union` declaration, the empty value created by `default` | `FV0049` |

## Not carried across assemblies

The contracts of an assembly travel with it, except for: generic or virtual ghost methods, operators, events and explicit interface implementations. See [Contracts across assemblies](/Probatum/language/boundaries/#contracts-across-assemblies).

## Other points

- The prelude is minimal: `object`, `string.Length`, the indexer of `string` and `string.IsNullOrEmpty`, arrays and `Arrays.Create`, and the constructors of the common exceptions (see [the prelude](/Probatum/language/boundaries/#the-prelude)). The rest of the BCL needs `contracts for` blocks.
- The verifier does not evaluate calls on literal values: `Sum(100) == 5050` needs a lemma, not a computation.
- The solver is Z3, at the pinned version 5.5.0 only.
