// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp.Symbols;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The calls from the method compiler.
    internal sealed partial class ContractManager
    {
        /// <summary>
        /// Reports the errors of the contract and of the body of a member, and proves it when it belongs to the perimeter.
        /// </summary>
        /// <param name="body">The bound body after the flow analysis, or null for a member without body.</param>
        /// <param name="initializers">The field initializers that a constructor runs before its body.</param>
        internal void CheckMethod(
            MethodSymbol method, BoundBlock? body, ImmutableArray<BoundInitializer> initializers, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            if (!IsEnabled || method.IsImplicitlyDeclared && method.MethodKind is not (MethodKind.Constructor or MethodKind.StaticConstructor) || method.IsScriptInitializer)
                return;

            var contract = GetContract(method);
            diagnostics.AddRange(contract.Diagnostics);
            if (body is { HasAnyErrors: false })
                BodyChecker.Check(this, method, body, diagnostics);
        }

        /// <summary>Reports the errors of the declaration of a type.</summary>
        internal void CheckType(SourceMemberContainerTypeSymbol type, BindingDiagnosticBag diagnostics)
        {
            // The compiler allows the subclasses in the whole assembly. A datatype is complete inside of its own declaration.
            if (IsVerificationEnabled
                && type.BaseTypeNoUseSiteDiagnostics is { IsClosed: true } parent
                && !IsExcluded(type)
                && !isInside(type, parent.OriginalDefinition))
            {
                diagnostics.Add(VerificationDiagnostic.ClosedTypeExtended, type.GetFirstLocation(), type, parent);
            }

            static bool isInside(NamedTypeSymbol type, NamedTypeSymbol container)
            {
                for (var current = type.ContainingType; current is object; current = current.ContainingType)
                {
                    if (current.OriginalDefinition.Equals(container, TypeCompareKind.AllIgnoreOptions))
                        return true;
                }

                return false;
            }
        }

        /// <summary>Reports the errors of the declarations that have no symbol: <c>contracts for</c> and the subset types.</summary>
        internal void CheckDeclarations(BindingDiagnosticBag diagnostics)
        {
            if (!IsEnabled)
                return;

            foreach (var diagnostic in _outOfBand.Value.GetDiagnostics())
                diagnostics.Add(diagnostic);

            foreach (var type in SubsetTypes.OrderBy(t => t.Name, System.StringComparer.Ordinal))
                diagnostics.AddRange(type.Diagnostics);
        }
    }
}
