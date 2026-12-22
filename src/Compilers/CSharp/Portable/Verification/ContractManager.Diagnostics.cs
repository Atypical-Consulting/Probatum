// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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

            // The type could not be loaded without the member.
            if (IsGhost(method) && GetBaseMethods(method).Any(m => !IsGhost(m)))
                diagnostics.Add(VerificationDiagnostic.GhostInCompiledCode, method.GetFirstLocationOrNone(), method.AssociatedSymbol ?? method);

            if (body is { HasAnyErrors: false })
            {
                foreach (var guard in contract.Requires.Where(r => r.Exception is object && !r.Condition.HasAnyErrors))
                    BodyChecker.Check(this, method, guard.Condition, diagnostics);

                BodyChecker.Check(this, method, body, diagnostics);
            }

            if (IsVerified(method) && !IsTrusted(method) && body is not { HasAnyErrors: true } && !diagnostics.HasAnyErrors())
                Prove(method, body, initializers, diagnostics, cancellationToken);
            else if (IsVerificationEnabled && IsExcluded(method))
                ReportTrusted(method, body);
        }

        /// <summary>
        /// The compiler writes the member, and the logic interprets it: the constructors of the datatypes and of the unions, and the
        /// accessors that every caller replaces by the field.
        /// </summary>
        private bool IsTrusted(MethodSymbol method)
            => method.MethodKind == MethodKind.Constructor && (IsDatatype(method.ContainingType) || method is SynthesizedUnionCtor)
                || method.AssociatedSymbol is PropertySymbol property && GetStoredField(property) is object && GetBaseMethods(method).IsEmpty;

        /// <summary>Reports the errors of the declaration of a type.</summary>
        internal void CheckType(SourceMemberContainerTypeSymbol type, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            // The compiler allows the subclasses in the whole assembly. A datatype is complete inside of its own declaration.
            if (IsVerificationEnabled
                && type.BaseTypeNoUseSiteDiagnostics is { IsClosed: true } parent
                && !IsExcluded(type)
                && !isInside(type, parent.OriginalDefinition))
            {
                diagnostics.Add(VerificationDiagnostic.ClosedTypeExtended, type.GetFirstLocation(), parent, type);
            }

            // The member is proved against its own contract only, and the callers of the interface assume the one of the interface.
            if (IsVerificationEnabled && !IsExcluded(type) && FindInheritedImplementation(type) is { } implemented)
            {
                diagnostics.Add(VerificationDiagnostic.NotSupportedInVerifiedCode, type.GetFirstLocation(),
                    $"an implementation of '{implemented}' inherited from a base class that does not implement the interface");
            }

            if (GetDeclaredInvariant(type) is { } invariant)
            {
                diagnostics.AddRange(invariant.Diagnostics);
                if (IsVerificationEnabled && !IsExcluded(type) && !invariant.Diagnostics.HasAnyErrors())
                    Prove(invariant, diagnostics, cancellationToken);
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

        /// <summary>
        /// The first interface member with a contract or a nullable flow attribute that the type implements by a member of a base class,
        /// when that member does not implement the interface member itself. The type can declare the member again, or the base class
        /// can implement the interface.
        /// </summary>
        private MethodSymbol? FindInheritedImplementation(NamedTypeSymbol type)
        {
            if (type.IsInterface)
                return null;

            foreach (var @interface in type.AllInterfacesNoUseSiteDiagnostics)
            {
                foreach (var member in @interface.GetMembers())
                {
                    if (member is MethodSymbol candidate
                        && type.FindImplementationForInterfaceMember(candidate) is MethodSymbol implementation
                        && !implementation.ContainingType.IsInterface
                        && !implementation.ContainingType.OriginalDefinition.Equals(type.OriginalDefinition, TypeCompareKind.AllIgnoreOptions)
                        && !GetBaseMethods(implementation).Any(m => m.OriginalDefinition == (object)candidate.OriginalDefinition
                            && m.ContainingType.Equals(candidate.ContainingType, TypeCompareKind.AllIgnoreOptions))
                        && (GetEffectiveContract(candidate).IsSpecified || hasNullFlow(candidate)))
                    {
                        return candidate;
                    }
                }
            }

            return null;

            static bool hasNullFlow(MethodSymbol method)
                => (method.ReturnTypeFlowAnalysisAnnotations & FlowAnalysisAnnotations.MaybeNull) != 0
                    || method.Parameters.Any(p => (p.FlowAnalysisAnnotations & (FlowAnalysisAnnotations.AllowNull | FlowAnalysisAnnotations.MaybeNull)) != 0);
        }

        /// <summary>Reports the errors of the declarations that have no symbol: <c>contracts for</c> and the subset types.</summary>
        internal void CheckDeclarations(BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            if (!IsEnabled)
                return;

            foreach (var diagnostic in _outOfBand.Value.GetDiagnostics())
                diagnostics.Add(diagnostic);

            foreach (var declaration in _compilation.SyntaxTrees.SelectMany(t => GetDeclarations<ContractsForDeclarationSyntax>(t.GetRoot(cancellationToken))))
                ReportTrusted(declaration);

            foreach (var type in SubsetTypes.OrderBy(t => t.Name, System.StringComparer.Ordinal))
            {
                diagnostics.AddRange(type.Diagnostics);
                if (IsVerificationEnabled && !type.Diagnostics.HasAnyErrors())
                    Prove(type, diagnostics, cancellationToken);
            }
        }
    }
}
