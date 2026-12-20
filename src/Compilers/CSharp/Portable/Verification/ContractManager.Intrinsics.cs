// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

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

            return symbol is PropertySymbol { Name: "Length" } or MethodSymbol { Name: "get_Length" } && type.SpecialType == SpecialType.System_Array;
        }

        /// <summary>
        /// The call has a value and no effect: a pure member, an intrinsic function, or the getter of an automatic property.
        /// </summary>
        internal bool IsUsableInSpecification(BoundExpression node, MethodSymbol method)
        {
            if (method.MethodKind == MethodKind.DelegateInvoke)
                return node is BoundCall { ReceiverOpt: BoundParameter { ParameterSymbol: var parameter } } && IsPure(parameter);

            return IsPure(method) || IsIntrinsic(method) || IsAutoPropertyGetter(method) || DatatypeInfo.IsDatatypeMember(method);
        }

        internal static bool IsAutoPropertyGetter(MethodSymbol method)
            => method.OriginalDefinition is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: SourcePropertySymbolBase { IsAutoProperty: true } property }
                && !property.IsVirtual && !property.IsOverride;
    }

    /// <summary>
    /// A closed hierarchy of positional records, like <c>closed record Tree</c>: the verifier sees it as an algebraic datatype.
    /// </summary>
    internal static class DatatypeInfo
    {
        /// <summary>The closed base record of the hierarchy that the type belongs to, or null if it is an ordinary type.</summary>
        internal static NamedTypeSymbol? GetDatatype(TypeSymbol? type)
        {
            if (type is not NamedTypeSymbol { IsRecord: true, TypeKind: TypeKind.Class } named)
                return null;

            var root = named.IsClosed ? named : named.BaseTypeNoUseSiteDiagnostics is { IsClosed: true, IsRecord: true } parent ? parent : null;
            return root is object && IsImmutableHierarchy(root) ? root : null;
        }

        internal static bool IsDatatype(TypeSymbol? type) => GetDatatype(type) is object;

        internal static ImmutableArray<NamedTypeSymbol> GetConstructors(NamedTypeSymbol datatype)
            => datatype.GetTypeMembers().WhereAsArray(t => t.BaseTypeNoUseSiteDiagnostics is { } parent && parent.Equals(datatype, TypeCompareKind.AllIgnoreOptions));

        /// <summary>The properties of the positional parameters, in order.</summary>
        internal static ImmutableArray<PropertySymbol> GetComponents(NamedTypeSymbol constructor)
            => constructor.GetMembers().OfType<PropertySymbol>().Where(p => p.OriginalDefinition is SynthesizedRecordPropertySymbol).ToImmutableArray();

        /// <summary>
        /// The values are built bottom up and never change: every component is positional and has no setter that is usable after
        /// the construction. This is what makes the structural recursion terminate.
        /// </summary>
        private static bool IsImmutableHierarchy(NamedTypeSymbol root)
            => root.BaseTypeNoUseSiteDiagnostics?.SpecialType == SpecialType.System_Object
                && !root.GetMembers().OfType<FieldSymbol>().Any(f => !f.IsStatic)
                && GetConstructors(root.OriginalDefinition).All(c => c is { IsSealed: true, IsRecord: true, Arity: 0 }
                    && c.GetMembers().OfType<FieldSymbol>().Where(f => !f.IsStatic).All(f => f.AssociatedSymbol is SynthesizedRecordPropertySymbol { SetMethod: null or { IsInitOnly: true } }));

        /// <summary>A member that the compiler generates for a datatype and that the verifier interprets.</summary>
        internal static bool IsDatatypeMember(MethodSymbol method)
            => GetDatatype(method.ContainingType) is object
                && method.OriginalDefinition is { AssociatedSymbol: SynthesizedRecordPropertySymbol, MethodKind: MethodKind.PropertyGet }
                    or { MethodKind: MethodKind.UserDefinedOperator, Name: WellKnownMemberNames.EqualityOperatorName or WellKnownMemberNames.InequalityOperatorName, IsImplicitlyDeclared: true };
    }
}
