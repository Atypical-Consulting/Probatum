// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    internal sealed partial class ContractManager
    {
        /// <summary>The type only exists in the specifications.</summary>
        internal static bool IsGhostType(NamedTypeSymbol type)
            => GetGhostCollection(type) != GhostCollectionKind.None || IsPreludeType(type, "ContractFunctions");

        /// <summary>
        /// The verifier knows the meaning of the member: it needs no contract.
        /// </summary>
        internal bool IsIntrinsic(Symbol symbol)
        {
            symbol = symbol.OriginalDefinition;
            if (symbol.ContainingType is not { } type)
                return false;

            if (IsGhostType(type))
                return true;

            // The arithmetic of 'integer'. The functions with a name, like Pow, need a contract.
            if (type.Equals(IntegerType))
                return symbol is MethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } or PropertySymbol { Name: "Zero" or "One" or "MinusOne", IsStatic: true }
                    || symbol is MethodSymbol { AssociatedSymbol: { } property } && IsIntrinsic(property);

            if (type.SpecialType == SpecialType.System_Nullable_T)
                return symbol is MethodSymbol { Name: "get_HasValue" or "get_Value" or "GetValueOrDefault" or ".ctor" or "op_Implicit" or "op_Explicit" } or PropertySymbol;

            if (Logic.IsFloating(type))
                return symbol is MethodSymbol { Name: "IsNaN" or "IsFinite" or "IsInfinity" or "IsPositiveInfinity" or "IsNegativeInfinity", IsStatic: true, ParameterCount: 1 };

            if (Logic.IsSpan(type))
            {
                return symbol is PropertySymbol { Name: "Length" or "IsEmpty" or "Empty" } or PropertySymbol { IsIndexer: true } or MethodSymbol { Name: "Slice" }
                    || symbol is MethodSymbol { AssociatedSymbol: { } accessed } && IsIntrinsic(accessed)
                    || symbol is MethodSymbol { MethodKind: MethodKind.Constructor } constructor && (constructor.ParameterCount == 0 || constructor.Parameters[0].Type is ArrayTypeSymbol);
            }

            if (type is { Name: "MemoryExtensions", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } })
                return symbol is MethodSymbol { Name: "AsSpan", Parameters: [{ Type: ArrayTypeSymbol }, .. var bounds] } && bounds.All(b => b.Type.SpecialType == SpecialType.System_Int32);

            // The constructors of a union build a case, or the empty value that the logic refuses.
            // A constructor written in the body of a union is an ordinary member, and refuses the union (GetUnionCases). The marked
            // union of another assembly has no other.
            if (IsUnionDeclaration(type))
                return symbol is SynthesizedUnionCtor || symbol is MethodSymbol { MethodKind: MethodKind.Constructor } && type.OriginalDefinition.DeclaringCompilation != _compilation;

            return symbol is PropertySymbol { Name: "Length" } or MethodSymbol { Name: "get_Length" } && type.SpecialType == SpecialType.System_Array;
        }

        /// <summary>
        /// The call has a value and no effect: a pure member, an intrinsic function, or the getter of an automatic property.
        /// </summary>
        internal bool IsUsableInSpecification(BoundExpression node, MethodSymbol method)
        {
            if (method.MethodKind == MethodKind.DelegateInvoke)
                return node is BoundCall { ReceiverOpt: BoundParameter { ParameterSymbol: var parameter } } && IsPure(parameter);

            return IsPure(method) || IsIntrinsic(method) || method is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: PropertySymbol property } && GetStoredField(property) is object || IsDatatypeMember(method);
        }

        /// <summary>The project of the type has proven that its constructors give a value to every field.</summary>
        internal bool IsInitialized(NamedTypeSymbol type) => _outOfBand.Value.InitializedTypes.Contains(type.OriginalDefinition);

        #region Automatic properties

        /// <summary>The field that a read or an assignment of the property uses directly, or null when the property is a member to call.</summary>
        internal FieldSymbol? GetStoredField(PropertySymbol property)
            => property.IsVirtual || property.IsOverride || property.IsAbstract ? null : GetBackingField(property);

        /// <summary>The field that contains the value of an automatic property, or null.</summary>
        internal FieldSymbol? GetBackingField(PropertySymbol property)
            => property.OriginalDefinition is SourcePropertySymbolBase { IsAutoProperty: true, BackingField: { } field } source && source.DeclaringCompilation == _compilation ? field
                : _outOfBand.Value.StoredProperties.TryGetValue(property.OriginalDefinition, out var stored) ? stored : null;

        #endregion

        #region Datatypes

        // A closed hierarchy of positional records, like "closed record Tree": the verifier sees it as an algebraic datatype.

        /// <summary>The closed base record of the hierarchy that the type belongs to, or null if it is an ordinary type.</summary>
        internal NamedTypeSymbol? GetDatatype(TypeSymbol? type)
        {
            if (type is not NamedTypeSymbol { IsRecord: true, TypeKind: TypeKind.Class } named)
                return null;

            var root = named.IsClosed ? named : named.BaseTypeNoUseSiteDiagnostics is { IsClosed: true, IsRecord: true } parent ? parent : null;
            return root is object && IsImmutableHierarchy(root) ? root : null;
        }

        internal bool IsDatatype(TypeSymbol? type) => GetDatatype(type) is object;

        internal static ImmutableArray<NamedTypeSymbol> GetConstructors(NamedTypeSymbol datatype)
            => datatype.GetTypeMembers().WhereAsArray(t => t.BaseTypeNoUseSiteDiagnostics is { } parent && parent.Equals(datatype, TypeCompareKind.AllIgnoreOptions));

        /// <summary>The properties of the positional parameters, in order.</summary>
        internal ImmutableArray<PropertySymbol> GetComponents(NamedTypeSymbol constructor)
            => _outOfBand.Value.Datatypes.TryGetValue(constructor.OriginalDefinition, out var names)
                ? names.SelectAsArray((name, constructor) => constructor.GetMembers(name).OfType<PropertySymbol>().Single(), constructor)
                : constructor.GetMembers().OfType<PropertySymbol>().Where(IsComponent).ToImmutableArray();

        private static bool IsComponent(Symbol? symbol) => symbol?.OriginalDefinition is SynthesizedRecordPropertySymbol;

        /// <summary>
        /// The values are built bottom up and never change: every component is positional and has no setter that is usable after
        /// the construction. This is what makes the structural recursion terminate.
        /// </summary>
        /// <remarks>The metadata do not say which properties are positional: the assembly that declares the type does.</remarks>
        private bool IsImmutableHierarchy(NamedTypeSymbol root)
            => root.DeclaringCompilation != _compilation
                ? _outOfBand.Value.Datatypes.ContainsKey(root.OriginalDefinition)
                : root.BaseTypeNoUseSiteDiagnostics?.SpecialType == SpecialType.System_Object
                    && !HasDeclaredEquality(root)
                    && !root.GetMembers().OfType<FieldSymbol>().Any(f => !f.IsStatic)
                    && GetConstructors(root.OriginalDefinition).All(c => c is { IsSealed: true, IsRecord: true, Arity: 0 }
                        && !HasDeclaredEquality(c)
                        && c.GetMembers().OfType<FieldSymbol>().Where(f => !f.IsStatic).All(f => f.AssociatedSymbol is SynthesizedRecordPropertySymbol { SetMethod: null or { IsInitOnly: true } }));

        /// <summary>The operator <c>==</c> of the record calls these members.</summary>
        private static bool HasDeclaredEquality(NamedTypeSymbol record)
            => record.GetMembers().Any(m => m is { IsImplicitlyDeclared: false, Name: WellKnownMemberNames.ObjectEquals or "EqualityContract" });

        /// <summary>
        /// The equality that the compiled code computes for the components of a record is the one of the values of the logic. The
        /// class of a component can override <see cref="object.Equals(object)"/>, or have a subclass that does.
        /// </summary>
        internal bool HasStructuralEquality(TypeSymbol type)
        {
            var visited = new HashSet<NamedTypeSymbol>(ReferenceEqualityComparer.Instance);
            return isStructural(type);

            bool isStructural(TypeSymbol type)
            {
                if (type.IsNullableType())
                    return isStructural(type.GetNullableUnderlyingType());

                if (type.IsArray() || type.IsEnumType() || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_Decimal or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_String || type.SpecialType.IsIntegralType() || type.Equals(IntegerType))
                    return true;

                if (type is not NamedTypeSymbol named)
                    return false;

                if (named.IsTupleType)
                    return named.TupleElementTypesWithAnnotations.All(e => isStructural(e.Type));

                if (GetDatatype(named) is { } datatype)
                {
                    // The components are made of the type arguments and of types that the first visit has seen. An instantiation can contain
                    // a bigger one, without end.
                    return visited.Add(datatype.OriginalDefinition)
                        ? GetConstructors(datatype).All(c => GetComponents(c).All(p => isStructural(p.Type)))
                        : datatype.TypeArgumentsWithAnnotationsNoUseSiteDiagnostics.All(a => isStructural(a.Type));
                }

                if (named is not { TypeKind: TypeKind.Class, IsSealed: true, IsRecord: false })
                    return false;

                for (NamedTypeSymbol? current = named; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseTypeNoUseSiteDiagnostics)
                {
                    if (current.GetMembers(WellKnownMemberNames.ObjectEquals).Any(m => m.IsOverride) || current.AllInterfacesNoUseSiteDiagnostics.Any(i => i.Name == "IEquatable"))
                        return false;
                }

                return true;
            }
        }

        /// <summary>A member that the compiler generates for a datatype and that the verifier interprets.</summary>
        internal bool IsDatatypeMember(MethodSymbol method)
            => method is { MethodKind: MethodKind.PropertyGet } ? GetDatatype(method.ContainingType) is object && GetComponents(method.ContainingType).Contains((PropertySymbol)method.AssociatedSymbol)
                // Nobody can declare the equality operators of a record.
                : method is { MethodKind: MethodKind.UserDefinedOperator, Name: WellKnownMemberNames.EqualityOperatorName or WellKnownMemberNames.InequalityOperatorName } && IsDatatype(method.ContainingType);

        /// <summary>The constructor whose parameters are the components.</summary>
        internal bool IsPositionalConstructor(MethodSymbol constructor)
            => constructor.DeclaringCompilation == _compilation
                ? constructor.OriginalDefinition is SynthesizedPrimaryConstructor || constructor.IsImplicitlyDeclared && constructor.ParameterCount == 0
                : constructor.Parameters.SelectAsArray(p => p.Type).SequenceEqual(GetComponents(constructor.ContainingType).SelectAsArray(c => c.Type), (x, y) => x.Equals(y, TypeCompareKind.AllIgnoreOptions));

        internal bool IsPositionalDeconstruct(MethodSymbol method)
            => method.OriginalDefinition is SynthesizedRecordDeconstruct || _outOfBand.Value.Datatypes.ContainsKey(method.ContainingType.OriginalDefinition);

        #endregion

        #region Unions

        // A union of C# 15, like "union Rsi(NotReady, Reading)": the verifier sees it as a datatype with a constructor for each case.

        /// <summary>A <c>union</c> declaration of this compilation, or of another one whose compiler has marked it in the contracts.</summary>
        /// <remarks>
        /// The metadata of another assembly do not tell a <c>union</c> declaration from a custom union: only the mark does, and the
        /// marks are only read in a reference.
        /// </remarks>
        internal bool IsUnionDeclaration(TypeSymbol? type)
            => type?.OriginalDefinition is NamedTypeSymbol definition
                && (definition.DeclaringCompilation == _compilation
                    ? definition is SourceMemberContainerTypeSymbol { IsUnionDeclaration: true }
                    : Logic.IsUnion(definition) && _outOfBand.Value.Unions.Contains(definition));

        /// <summary>
        /// The cases of a union that the logic can represent, or default. A pattern tests the type of the content, and not the case
        /// that has built the union: the cases must be disjoint, so that a value built from one case is not recognized by another one.
        /// </summary>
        internal ImmutableArray<TypeSymbol> GetUnionCases(NamedTypeSymbol union)
        {
            // ponytail: a generic union, or a member declared in the body of a union, is refused until a program needs one. The
            // compiler of another assembly marks a union only without such members. The cases are checked again: their types can
            // have changed since.
            if (!IsUnionDeclaration(union) || union.IsGenericType || union.OriginalDefinition.DeclaringCompilation == _compilation && !union.GetMembers().All(isSynthesized))
                return default;

            var cases = union.UnionCaseTypesNoUseSiteDiagnostics;
            if (cases.IsEmpty || !cases.All(c => c is NamedTypeSymbol { IsValueType: true } && !c.IsNullableType() || c is NamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true } || IsDatatype(c)))
                return default;

            var discarded = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            for (int i = 0; i < cases.Length; i++)
            {
                for (int j = 0; j < cases.Length; j++)
                {
                    if (i != j && _compilation.Conversions.ClassifyImplicitConversionFromType(cases[i], cases[j], ref discarded).Exists)
                        return default;
                }
            }

            return cases;

            static bool isSynthesized(Symbol member)
                => member.IsImplicitlyDeclared
                    || member is SynthesizedUnionCtor or SynthesizedUnionValuePropertySymbol
                    || member is MethodSymbol { AssociatedSymbol: SynthesizedUnionValuePropertySymbol } or FieldSymbol { AssociatedSymbol: SynthesizedUnionValuePropertySymbol };
        }

        /// <summary>
        /// The content of a case of a union can have the type. A value type or a sealed class is the exact type of its values, which
        /// convert to the type by identity, reference or boxing; the values of a datatype can have a type derived from it.
        /// </summary>
        internal bool CanBeOfType(TypeSymbol @case, TypeSymbol type)
        {
            if (type.ContainsTypeParameter())
                return true;

            var discarded = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            var conversion = _compilation.Conversions.ClassifyBuiltInConversion(@case, type, isChecked: false, ref discarded);
            return @case.IsValueType || @case.IsSealed
                ? conversion.IsIdentity || conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing)
                : conversion.Exists;
        }

        #endregion
    }
}
