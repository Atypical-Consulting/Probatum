// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Probatum.Contracts;

// The contracts that every verified project knows (specification, "Appels hors du périmètre"). They are assumed, never
// proven: each one states less than the documentation of the member. The verifier itself defines the arrays, the operators
// of 'string' and 'integer', and 'string.Length' and the indexer of 'string', whose contracts are only here to be found.
[assembly: ContractSource(""""
using System;
using System.Collections.Generic;

contracts for object
{
    public object();
    public static pure bool ReferenceEquals(object objA, object objB)
        ensures result == (objA == objB);

    // Any class may override these members: nothing is known about the result, and no contract can use them.
    public bool Equals(object obj);
    public int GetHashCode();
    public string ToString();
}

contracts for string
{
    public int Length { get; }

    public char this[int index]
    {
        get
            requires 0 <= index && index < Length otherwise IndexOutOfRangeException;
    }

    public static pure bool IsNullOrEmpty(string value)
        ensures result == (value == null || value.Length == 0);
}

contracts for Arrays
{
    public static T[] Create<T>(int length, pure Func<int, T> init)
        requires length >= 0 otherwise OverflowException
        ensures fresh(result)
        ensures result.Length == length
        ensures forall i in 0..length => result[i] == init(i);
}

contracts for Span<T>
{
    public void Clear()
        modifies this
        ensures forall i in 0..Length => this[i] == default(T);

    public void Fill(T value)
        modifies this
        ensures forall i in 0..Length => this[i] == value;

    // The two spans can overlap: the elements are the ones that the source had before the call.
    public void CopyTo(Span<T> destination)
        requires Length <= destination.Length otherwise ArgumentException
        modifies destination.Slice(0, Length)
        ensures forall i in 0..Length => destination[i] == old(this[i]);

    public T[] ToArray()
        ensures fresh(result)
        ensures result[..] == this[..];
}

contracts for ReadOnlySpan<T>
{
    public void CopyTo(Span<T> destination)
        requires Length <= destination.Length otherwise ArgumentException
        modifies destination.Slice(0, Length)
        ensures forall i in 0..Length => destination[i] == old(this[i]);

    public T[] ToArray()
        ensures fresh(result)
        ensures result[..] == this[..];
}

contracts for Exception
{
    public Exception();
    public Exception(string message);
    public Exception(string message, Exception innerException);
}

contracts for ArgumentException
{
    public ArgumentException();
    public ArgumentException(string message);
    public ArgumentException(string message, string paramName);
}

contracts for ArgumentNullException
{
    public ArgumentNullException();
    public ArgumentNullException(string paramName);
    public ArgumentNullException(string paramName, string message);
}

contracts for ArgumentOutOfRangeException
{
    public ArgumentOutOfRangeException();
    public ArgumentOutOfRangeException(string paramName);
    public ArgumentOutOfRangeException(string paramName, string message);
}

contracts for ArithmeticException
{
    public ArithmeticException();
    public ArithmeticException(string message);
    public ArithmeticException(string message, Exception innerException);
}

contracts for DivideByZeroException
{
    public DivideByZeroException();
    public DivideByZeroException(string message);
    public DivideByZeroException(string message, Exception innerException);
}

contracts for FormatException
{
    public FormatException();
    public FormatException(string message);
    public FormatException(string message, Exception innerException);
}

contracts for IndexOutOfRangeException
{
    public IndexOutOfRangeException();
    public IndexOutOfRangeException(string message);
    public IndexOutOfRangeException(string message, Exception innerException);
}

contracts for InvalidCastException
{
    public InvalidCastException();
    public InvalidCastException(string message);
    public InvalidCastException(string message, Exception innerException);
}

contracts for InvalidOperationException
{
    public InvalidOperationException();
    public InvalidOperationException(string message);
    public InvalidOperationException(string message, Exception innerException);
}

contracts for KeyNotFoundException
{
    public KeyNotFoundException();
    public KeyNotFoundException(string message);
    public KeyNotFoundException(string message, Exception innerException);
}

contracts for NotImplementedException
{
    public NotImplementedException();
    public NotImplementedException(string message);
    public NotImplementedException(string message, Exception innerException);
}

contracts for NotSupportedException
{
    public NotSupportedException();
    public NotSupportedException(string message);
    public NotSupportedException(string message, Exception innerException);
}

contracts for NullReferenceException
{
    public NullReferenceException();
    public NullReferenceException(string message);
    public NullReferenceException(string message, Exception innerException);
}

contracts for OverflowException
{
    public OverflowException();
    public OverflowException(string message);
    public OverflowException(string message, Exception innerException);
}

contracts for TimeoutException
{
    public TimeoutException();
    public TimeoutException(string message);
    public TimeoutException(string message, Exception innerException);
}
"""")]
