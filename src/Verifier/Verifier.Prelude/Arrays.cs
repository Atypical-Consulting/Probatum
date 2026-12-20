// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Probatum.Contracts;

/// <summary>Creation of arrays whose elements are never null.</summary>
public static class Arrays
{
    /// <summary>Creates an array where the element <c>i</c> is <c>init(i)</c>.</summary>
    public static T[] Create<T>(int length, Func<int, T> init)
    {
        var result = new T[length];
        for (int i = 0; i < length; i++)
            result[i] = init(i);

        return result;
    }
}
