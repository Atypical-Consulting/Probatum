// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>What an expression is evaluated in: the state of the program, and the meaning of its names.</summary>
    internal sealed record Scope
    {
        public required Expr Heap { get; init; }

        /// <summary>The heap at the entry of the member.</summary>
        public required Expr OldHeap { get; init; }

        /// <summary>The states that <c>old@label</c> refers to.</summary>
        public ImmutableDictionary<LabelSymbol, (Expr Heap, ImmutableDictionary<Symbol, Expr> Variables)> Labels { get; init; } = ImmutableDictionary.Create<LabelSymbol, (Expr, ImmutableDictionary<Symbol, Expr>)>(ReferenceEqualityComparer.Instance);

        /// <summary>The values of the parameters, the local variables and the variables of the contracts.</summary>
        public ImmutableDictionary<Symbol, Expr> Variables { get; init; } = s_noVariables;

        /// <summary>The values that replace the ones of <see cref="Variables"/> inside of <c>old</c>: the code can assign a parameter.</summary>
        public ImmutableDictionary<Symbol, Expr> OldVariables { get; init; } = s_noVariables;

        public Expr? This { get; init; }

        /// <summary>
        /// The expression runs, so that the operators of <c>decimal</c> round their result. The contracts and the ghost code are
        /// mathematics. The integers need no such distinction: the code proves that nothing overflows.
        /// </summary>
        public bool IsCompiled { get; init; }

        /// <summary>The value before the <c>?.</c> operator.</summary>
        public Expr? ConditionalReceiver { get; init; }

        /// <summary>Gives the type arguments of the member whose contract or body is being translated.</summary>
        public TypeMap? TypeMap { get; init; }

        /// <summary>The fuel of the calls to the functions of <see cref="FueledGroup"/>, in the definition of one of them.</summary>
        public Expr? Fuel { get; init; }
        public ImmutableHashSet<MethodSymbol> FueledGroup { get; init; } = [];

        /// <summary>The <c>opaque</c> functions whose body is visible.</summary>
        public ImmutableHashSet<MethodSymbol> Revealed { get; init; } = [];

        /// <summary>The operands that have already been evaluated, because the order of the effects matters.</summary>
        public IReadOnlyDictionary<BoundExpression, Expr>? Values { get; init; }

        /// <summary>Gives a name to the components of the new values, to know which ones the proofs use.</summary>
        public Func<BoundExpression, Expr, Expr>? Track { get; init; }

        private static readonly ImmutableDictionary<Symbol, Expr> s_noVariables = ImmutableDictionary.Create<Symbol, Expr>(ReferenceEqualityComparer.Instance);

        public Scope With(Symbol symbol, Expr value) => this with { Variables = Variables.SetItem(symbol, value) };

        /// <summary>The state of <c>old(e)</c>.</summary>
        public Scope ToOld() => this with { Heap = OldHeap, Variables = Variables.SetItems(OldVariables) };

        public TypeSymbol Substitute(TypeSymbol type) => TypeMap is null ? type : TypeMap.SubstituteType(type).Type;

        public TypeWithAnnotations Substitute(TypeWithAnnotations type) => TypeMap is null ? type : TypeMap.SubstituteType(type);

        public MethodSymbol Substitute(MethodSymbol method)
        {
            if (TypeMap is null)
                return method;

            var definition = method.OriginalDefinition;
            var containingType = (NamedTypeSymbol)TypeMap.SubstituteType(method.ContainingType).Type;
            var member = definition.AsMember(containingType);
            return method.Arity == 0 ? member : member.Construct(method.TypeArgumentsWithAnnotations.SelectAsArray(TypeMap.SubstituteType));
        }
    }
}
