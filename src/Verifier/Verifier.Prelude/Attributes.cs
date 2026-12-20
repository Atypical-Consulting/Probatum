// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Probatum.Contracts;

/// <summary>
/// Takes a type or a member out of the verification. Its contract, if any, is assumed by its callers.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Constructor)]
public sealed class NotVerifiedAttribute : Attribute;

/// <summary>
/// Number of times the verifier may unfold the body of a pure function. The default is 2; <c>opaque</c> means 0.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property)]
public sealed class FuelAttribute(int depth) : Attribute
{
    public int Depth { get; } = depth;
}

/// <summary>
/// Carries <c>contracts for</c> declarations in the metadata of an assembly, as source text.
/// The compiler reads it from every reference, and writes it for the contracts of the assembly that it compiles.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ContractSourceAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}
