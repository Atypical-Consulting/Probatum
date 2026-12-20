// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Symbols;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>The modifiers that only exist in the specification language.</summary>
    [Flags]
    internal enum ContractModifiers
    {
        None = 0,
        Pure = 1,
        Ghost = 2,
        Lemma = 4,
        Opaque = 8,
        Owned = 16,
    }

    internal enum GhostCollectionKind
    {
        None,
        Sequence,
        Set,
        Multiset,
        Map,
    }

    /// <summary><c>requires P otherwise E</c></summary>
    internal sealed record Precondition(BoundExpression Condition, TypeSymbol? Exception);

    /// <summary><c>throws E ensures P</c></summary>
    internal sealed record ExceptionalPostcondition(TypeSymbol Exception, SyntaxNode Syntax, BoundExpression? Condition);

    /// <summary>
    /// The contract written on a method, a constructor or an accessor. It does not contain what is inherited or implicit.
    /// </summary>
    internal sealed class MemberContract
    {
        /// <summary>The definition that the conditions refer to. The caller substitutes its type parameters.</summary>
        public required MethodSymbol Method { get; init; }
        public required ImmutableArray<Precondition> Requires { get; init; }
        public required ImmutableArray<BoundExpression> Ensures { get; init; }
        public required ImmutableArray<ExceptionalPostcondition> Throws { get; init; }
        public required ImmutableArray<BoundExpression> Modifies { get; init; }
        public required ImmutableArray<BoundExpression> Reads { get; init; }

        /// <summary>The termination measure, empty when it must be inferred.</summary>
        public required ImmutableArray<BoundExpression> Decreases { get; init; }

        /// <summary>The position of <c>decreases *</c>, or null.</summary>
        public required Location? DecreasesStar { get; init; }

        /// <summary>The variable that stands for the returned value in the postconditions.</summary>
        public required LocalSymbol Result { get; init; }

        /// <summary>The errors found in the clauses.</summary>
        public required ImmutableArray<Diagnostic> Diagnostics { get; init; }

        /// <summary>Why the callers may rely on the contract, or false when there is nothing to rely on.</summary>
        public required bool IsSpecified { get; init; }
    }

    /// <summary>A declaration <c>type Nat = int n where n >= 0;</c></summary>
    internal sealed record SubsetType(
        string Name,
        string Namespace,
        Syntax.SubsetTypeDeclarationSyntax Syntax,
        TypeWithAnnotations BaseType,
        LocalSymbol Value,
        BoundExpression Condition,
        ImmutableArray<Diagnostic> Diagnostics);
}
