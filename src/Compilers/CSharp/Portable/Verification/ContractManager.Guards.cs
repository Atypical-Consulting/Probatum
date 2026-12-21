// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // "requires P otherwise E" is the only part of a contract that exists at run time.
    internal sealed partial class ContractManager
    {
        /// <summary>
        /// Throws the declared exceptions before the body runs. Only the clauses of the member itself have a guard: an override that
        /// inherits its contract does not check it.
        /// </summary>
        internal BoundBlock AddGuards(MethodSymbol method, BoundBlock body, TypeCompilationState compilationState, BindingDiagnosticBag diagnostics)
        {
            if (!IsEnabled || method.IsImplicitlyDeclared || method.DeclaringCompilation != _compilation)
                return body;

            var guards = ImmutableArray.CreateBuilder<BoundStatement>();
            foreach (var (condition, exception) in GetContract(method).Requires)
            {
                if (exception is null)
                    continue;

                var factory = new SyntheticBoundNodeFactory(method, condition.Syntax, compilationState, diagnostics);
                var error = factory.Throw(factory.New(GetGuardConstructor(method, exception)!));

                // The debug information of a method starts with its first instruction, which can be the one of a guard.
                guards.Add(factory.SequencePoint(condition.Syntax, factory.If(factory.Not(condition), error)));
            }

            if (guards.Count == 0)
                return body;

            // The other constructor runs first, because the guard can read the object.
            int position = body.Statements is [BoundExpressionStatement { Expression: BoundCall { Method.MethodKind: MethodKind.Constructor } }, ..] ? 1 : 0;
            return body.Update(body.Locals, body.LocalFunctions, body.HasUnsafeModifier, body.Instrumentation, body.Statements.InsertRange(position, guards));
        }

        private MethodSymbol? GetGuardConstructor(MethodSymbol method, TypeSymbol exception)
        {
            var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            return exception is NamedTypeSymbol { IsAbstract: false } type
                ? type.InstanceConstructors.FirstOrDefault(c => c.ParameterCount == 0 && AccessCheck.IsSymbolAccessible(c, method.ContainingType, ref useSiteInfo))
                : null;
        }
    }
}
