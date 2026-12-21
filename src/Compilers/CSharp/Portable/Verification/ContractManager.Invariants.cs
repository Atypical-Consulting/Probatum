// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>The <c>invariant</c> members of a class, and its <c>owned</c> fields.</summary>
    /// <param name="IsHidden">The class belongs to a reference, which only says that there is an invariant.</param>
    internal sealed record ClassInvariant(NamedTypeSymbol Type, ImmutableArray<BoundExpression> Conditions, ImmutableArray<FieldSymbol> OwnedFields, ImmutableArray<Diagnostic> Diagnostics, bool IsHidden = false);

    // The class invariants are an abbreviation for the dynamic frames: a predicate and a set of objects for each class.
    internal sealed partial class ContractManager
    {
        private readonly ConcurrentDictionary<NamedTypeSymbol, ClassInvariant?> _invariants = new(ReferenceEqualityComparer.Instance);

        /// <summary>The invariant that the declaration of a class contains, or null when it has none.</summary>
        private ClassInvariant? GetDeclaredInvariant(NamedTypeSymbol type)
            => !IsEnabled || type.TypeKind != TypeKind.Class ? null
                : type.DeclaringCompilation == _compilation ? _invariants.GetOrAdd(type, BindInvariant)
                : _outOfBand.Value.InvariantTypes.Contains(type) ? new ClassInvariant(type, [], [], [], IsHidden: true)
                : null;

        private ClassInvariant? BindInvariant(NamedTypeSymbol type)
        {
            var declarations = type.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<TypeDeclarationSyntax>().SelectMany(d => d.Members).OfType<InvariantDeclarationSyntax>().ToList();
            var owned = type.GetMembers().OfType<FieldSymbol>().Where(f => !f.IsStatic && IsOwned(f)).ToImmutableArray();
            if (declarations.Count == 0 && owned.IsEmpty)
                return null;

            var diagnostics = BindingDiagnosticBag.GetInstance(withDiagnostics: true, withDependencies: false);
            var conditions = ImmutableArray.CreateBuilder<BoundExpression>();
            foreach (var declaration in declarations)
            {
                // The member gives a meaning to "this". A static class and an interface have no object to describe.
                if (type.InstanceConstructors is not [var constructor, ..])
                {
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, declaration.Location, "an invariant belongs to a type that has instances");
                    continue;
                }

                // Only the member, not its parameters: a name in the invariant is a member of the type, even when a parameter of the constructor has the same name.
                var binder = GetScope(declaration).WithContainingMemberOrLambda(constructor);
                var condition = new ContractBinder(binder, ContractContext.Ghost).BindSpecification(declaration.Condition, diagnostics);
                SpecificationChecker.Check(this, condition, owner: null, checkVisibility: false, diagnostics);
                conditions.Add(condition);
            }

            return new ClassInvariant(type, conditions.ToImmutable(), owned, diagnostics.ToReadOnlyAndFree().Diagnostics);
        }

        private bool IsOwned(FieldSymbol field) => (GetModifiers(field.AssociatedSymbol ?? field) & ContractModifiers.Owned) != 0;

        internal bool HasDeclaredInvariant(NamedTypeSymbol type) => GetDeclaredInvariant(type) is object;

        /// <summary>The closest class that has an invariant: the type itself, or one of its base classes.</summary>
        internal NamedTypeSymbol? GetInvariantType(TypeSymbol? type)
        {
            for (var current = type as NamedTypeSymbol; current is object; current = current.BaseTypeNoUseSiteDiagnostics)
            {
                if (GetDeclaredInvariant(current.OriginalDefinition) is object)
                    return current;
            }

            return null;
        }

        internal ClassInvariant GetInvariant(NamedTypeSymbol type) => GetDeclaredInvariant(type.OriginalDefinition)!;

        /// <summary>
        /// The member can only be called on an object that satisfies its invariant, and it leaves it in this state. A private
        /// member says what it needs.
        /// </summary>
        internal static bool HasImplicitInvariant(MethodSymbol method)
            => !method.IsStatic && method.DeclaredAccessibility != Accessibility.Private;
    }
}
