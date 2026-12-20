// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;
using integer = System.Numerics.BigInteger;

namespace Probatum.Contracts;

// The mathematical types only exist in the proofs. The compiler erases every use of them, so that their members have
// no implementation: they give the binder the signatures of the operations, whose meaning is defined by the verifier.

/// <summary>Immutable sequence of any length.</summary>
[CollectionBuilder(typeof(GhostCollections), nameof(GhostCollections.CreateSeq))]
public readonly struct seq<T>
{
    public integer Length => throw new GhostCodeException();
    public T this[integer index] => throw new GhostCodeException();
    public IEnumerator<T> GetEnumerator() => throw new GhostCodeException();
    public static seq<T> operator +(seq<T> left, seq<T> right) => throw new GhostCodeException();
    public static bool operator ==(seq<T> left, seq<T> right) => throw new GhostCodeException();
    public static bool operator !=(seq<T> left, seq<T> right) => throw new GhostCodeException();
    public override bool Equals(object? obj) => throw new GhostCodeException();
    public override int GetHashCode() => throw new GhostCodeException();
}

/// <summary>Finite set: <c>+</c> is the union, <c>*</c> the intersection, <c>-</c> the difference, <c>&lt;=</c> the inclusion.</summary>
[CollectionBuilder(typeof(GhostCollections), nameof(GhostCollections.CreateSet))]
public readonly struct set<T>
{
    public integer Count => throw new GhostCodeException();
    public IEnumerator<T> GetEnumerator() => throw new GhostCodeException();
    public static set<T> operator +(set<T> left, set<T> right) => throw new GhostCodeException();
    public static set<T> operator *(set<T> left, set<T> right) => throw new GhostCodeException();
    public static set<T> operator -(set<T> left, set<T> right) => throw new GhostCodeException();
    public static bool operator <=(set<T> left, set<T> right) => throw new GhostCodeException();
    public static bool operator >=(set<T> left, set<T> right) => throw new GhostCodeException();
    public static bool operator ==(set<T> left, set<T> right) => throw new GhostCodeException();
    public static bool operator !=(set<T> left, set<T> right) => throw new GhostCodeException();
    public override bool Equals(object? obj) => throw new GhostCodeException();
    public override int GetHashCode() => throw new GhostCodeException();
}

/// <summary>Finite set with multiplicities: <c>m[x]</c> is the number of occurrences of <c>x</c>.</summary>
[CollectionBuilder(typeof(GhostCollections), nameof(GhostCollections.CreateMultiset))]
public readonly struct multiset<T>
{
    public integer Count => throw new GhostCodeException();
    public integer this[T element] => throw new GhostCodeException();
    public IEnumerator<T> GetEnumerator() => throw new GhostCodeException();
    public static multiset<T> operator +(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static multiset<T> operator *(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static multiset<T> operator -(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static bool operator <=(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static bool operator >=(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static bool operator ==(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public static bool operator !=(multiset<T> left, multiset<T> right) => throw new GhostCodeException();
    public override bool Equals(object? obj) => throw new GhostCodeException();
    public override int GetHashCode() => throw new GhostCodeException();
}

/// <summary>Finite map. <c>m with { [k] = v }</c> is <c>m</c> where <c>k</c> maps to <c>v</c>.</summary>
[CollectionBuilder(typeof(GhostCollections), nameof(GhostCollections.CreateMap))]
public readonly struct map<TKey, TValue>
{
    public integer Count => throw new GhostCodeException();
    public set<TKey> Keys => throw new GhostCodeException();
    public TValue this[TKey key] => throw new GhostCodeException();
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => throw new GhostCodeException();
    public static bool operator ==(map<TKey, TValue> left, map<TKey, TValue> right) => throw new GhostCodeException();
    public static bool operator !=(map<TKey, TValue> left, map<TKey, TValue> right) => throw new GhostCodeException();
    public override bool Equals(object? obj) => throw new GhostCodeException();
    public override int GetHashCode() => throw new GhostCodeException();
}

/// <summary>Types the collection expressions whose target is a mathematical type.</summary>
public static class GhostCollections
{
    public static seq<T> CreateSeq<T>(ReadOnlySpan<T> items) => throw new GhostCodeException();
    public static set<T> CreateSet<T>(ReadOnlySpan<T> items) => throw new GhostCodeException();
    public static multiset<T> CreateMultiset<T>(ReadOnlySpan<T> items) => throw new GhostCodeException();
    public static map<TKey, TValue> CreateMap<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items) => throw new GhostCodeException();
}

/// <summary>The functions of the specification language. Verified projects import them with <c>global using static</c>.</summary>
public static class ContractFunctions
{
    /// <summary>The object was allocated since the entry of the method.</summary>
    public static bool fresh(object? reference) => throw new GhostCodeException();

    /// <summary>Every object of the set was allocated since the entry of the method.</summary>
    public static bool fresh(set<object> references) => throw new GhostCodeException();

    /// <summary>The fields of the object have their value at the entry of the method.</summary>
    public static bool unchanged(object? reference) => throw new GhostCodeException();

    /// <summary>The fields of every object of the set have their value at the entry of the method.</summary>
    public static bool unchanged(set<object> references) => throw new GhostCodeException();

    /// <summary>The elements of the sequence, without their order.</summary>
    public static multiset<T> multiset<T>(seq<T> elements) => throw new GhostCodeException();
}

/// <summary>Ghost code has been executed. The compiler erases it, so that this is a defect of the compiler.</summary>
public sealed class GhostCodeException() : InvalidOperationException("Ghost code cannot be executed.");
