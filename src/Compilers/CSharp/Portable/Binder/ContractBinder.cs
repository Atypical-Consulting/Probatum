// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp
{
    /// <summary>
    /// What the code being bound may contain, in addition to ordinary C#.
    /// </summary>
    [Flags]
    internal enum ContractContext
    {
        /// <summary>Ordinary compiled code.</summary>
        None = 0,
        /// <summary>
        /// Body of a pure member. It may use the ghost state and the mathematical types; the member is then ghost itself.
        /// </summary>
        Pure = 1,
        /// <summary>Contract, or ghost code: erased after the verification.</summary>
        Ghost = 2,
        /// <summary>There is a previous state: <c>old(e)</c> has a meaning.</summary>
        Old = 4,
    }

    /// <summary>
    /// Binds the code of a contract or a ghost statement, and brings the variables that it declares into scope.
    /// </summary>
    internal sealed class ContractBinder : LocalScopeBinder
    {
        private readonly ContractContext _context;
        private readonly ImmutableArray<LocalSymbol> _locals;

        /// <param name="context">The new context, or null to keep the one of <paramref name="next"/>.</param>
        internal ContractBinder(Binder next, ContractContext? context = null, ImmutableArray<LocalSymbol> locals = default)
            // The arithmetic of the contracts is mathematical: folding a constant must not report an overflow.
            : base(next, context is null ? next.Flags : (next.Flags & ~BinderFlags.CheckedRegion) | BinderFlags.UncheckedRegion)
        {
            _context = context ?? next.ContractContext;
            _locals = locals.NullToEmpty();
        }

        internal override ContractContext ContractContext => _context;

        protected override ImmutableArray<LocalSymbol> BuildLocals() => _locals;
    }

    /// <summary>
    /// Brings the parameters and the type parameters of the target of a <c>contracts for</c> member into scope, under the
    /// names that the declaration gives to them.
    /// </summary>
    internal sealed class ContractTargetBinder : Binder
    {
        private readonly ImmutableDictionary<string, Symbol> _symbols;

        internal ContractTargetBinder(ImmutableDictionary<string, Symbol> symbols, Binder next)
            : base(next)
        {
            _symbols = symbols;
        }

        internal override void LookupSymbolsInSingleBinder(
            LookupResult result, string name, int arity, ConsList<TypeSymbol> basesBeingResolved, LookupOptions options, Binder originalBinder, bool diagnose, ref CompoundUseSiteInfo<AssemblySymbol> useSiteInfo)
        {
            if ((options & (LookupOptions.NamespaceAliasesOnly | LookupOptions.LabelsOnly)) != 0 || !_symbols.TryGetValue(name, out var symbol))
                return;

            result.MergeEqual(originalBinder.CheckViability(symbol, arity, options, null, diagnose, ref useSiteInfo));
        }
    }
}
