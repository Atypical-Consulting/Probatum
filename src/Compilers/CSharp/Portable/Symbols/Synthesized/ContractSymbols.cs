// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp.Symbols
{
    internal enum ContractLocalKind
    {
        /// <summary>Variable of a quantifier, a comprehension or a <c>forall</c> statement.</summary>
        QuantifierVariable,
        /// <summary><c>result</c> in a postcondition.</summary>
        Result,
        /// <summary><c>ghost index i</c> of a <c>foreach</c>.</summary>
        GhostIndex,
        /// <summary>The value constrained by the predicate of a subset type.</summary>
        SubsetValue,
    }

    /// <summary>
    /// A variable that a contract introduces, and that never exists in the compiled code.
    /// </summary>
    internal sealed class ContractLocalSymbol : LocalSymbol
    {
        private readonly Symbol _containingSymbol;
        private readonly TypeWithAnnotations _type;
        private readonly SyntaxNode _syntax;
        private readonly SyntaxToken _identifier;

        internal ContractLocalSymbol(ContractLocalKind kind, Symbol containingSymbol, string name, TypeWithAnnotations type, SyntaxNode syntax, SyntaxToken identifier = default)
        {
            Kind = kind;
            Name = name;
            _containingSymbol = containingSymbol;
            _type = type;
            _syntax = syntax;
            _identifier = identifier;
        }

        internal new ContractLocalKind Kind { get; }
        public override string Name { get; }
        public override TypeWithAnnotations TypeWithAnnotations => _type;
        public override Symbol ContainingSymbol => _containingSymbol;
        public override RefKind RefKind => RefKind.None;
        internal override bool HasSourceLocation => true;
        internal override SyntaxToken IdentifierToken => _identifier;
        internal override SyntaxNode GetDeclaratorSyntax() => _syntax;
        internal override SyntaxNode? ScopeDesignatorOpt => null;
        public override ImmutableArray<SyntaxReference> DeclaringSyntaxReferences => [_syntax.GetReference()];
        public override ImmutableArray<Location> Locations => [_identifier.SyntaxTree is null ? _syntax.GetLocation() : _identifier.GetLocation()];

        // Not assignable: its value is given by the contract.
        internal override LocalDeclarationKind DeclarationKind => LocalDeclarationKind.ForEachIterationVariable;
        internal override SynthesizedLocalKind SynthesizedKind => SynthesizedLocalKind.UserDefined;
        internal override bool IsImportedFromMetadata => false;
        internal override bool IsPinned => false;
        internal override bool IsKnownToReferToTempIfReferenceType => false;
        internal override bool IsCompilerGenerated => false;
        internal override ScopedKind Scope => ScopedKind.None;
        internal override ConstantValue? GetConstantValue(SyntaxNode node, LocalSymbol inProgress, BindingDiagnosticBag? diagnostics = null) => null;
        internal override ReadOnlyBindingDiagnostic<AssemblySymbol> GetConstantValueDiagnostics(BoundExpression boundInitValue) => ReadOnlyBindingDiagnostic<AssemblySymbol>.Empty;

        internal override LocalSymbol WithSynthesizedLocalKindAndSyntax(
            SynthesizedLocalKind kind, SyntaxNode syntax
#if DEBUG
            ,
            [System.Runtime.CompilerServices.CallerLineNumber] int createdAtLineNumber = 0,
            [System.Runtime.CompilerServices.CallerFilePath] string? createdAtFilePath = null
#endif
            )
            => throw ExceptionUtilities.Unreachable();
    }

    /// <summary>
    /// A ghost member that a <c>contracts for</c> declaration adds to an existing type, like <c>List&lt;T&gt;.Model</c>.
    /// It is a field, because it is a part of the state of the object for the verifier.
    /// </summary>
    internal sealed class ContractGhostFieldSymbol : SynthesizedFieldSymbolBase
    {
        private readonly TypeWithAnnotations _type;
        private readonly SyntaxNode _syntax;

        internal ContractGhostFieldSymbol(NamedTypeSymbol containingType, string name, bool isStatic, TypeWithAnnotations type, SyntaxNode syntax)
            : base(containingType, name, DeclarationModifiers.Public, isReadOnly: true, isStatic)
        {
            _type = type;
            _syntax = syntax;
        }

        internal override bool SuppressDynamicAttribute => true;
        internal override RequiresUnsafeMode GetRequiresUnsafeMode(ConsList<FieldSymbol> fieldsBeingBound) => RequiresUnsafeMode.None;
        public override RefKind RefKind => RefKind.None;
        public override ImmutableArray<CustomModifier> RefCustomModifiers => [];
        public override ImmutableArray<Location> Locations => [_syntax.GetLocation()];
        internal override TypeWithAnnotations GetFieldType(ConsList<FieldSymbol> fieldsBeingBound) => _type;
    }

    /// <summary>
    /// A ghost method that a <c>contracts for</c> declaration adds to an existing type. It has no body: its callers only know its
    /// contract.
    /// </summary>
    internal sealed class ContractGhostMethodSymbol : SynthesizedMethodSymbol
    {
        private readonly NamedTypeSymbol _container;
        private readonly SyntaxNode _syntax;

        internal ContractGhostMethodSymbol(
            NamedTypeSymbol container, string name, bool isStatic, TypeWithAnnotations returnType, ImmutableArray<(string Name, TypeWithAnnotations Type)> parameters, SyntaxNode syntax, PropertySymbol? property = null)
        {
            _container = container;
            _syntax = syntax;
            Name = name;
            IsStatic = isStatic;
            ReturnTypeWithAnnotations = returnType;
            AssociatedSymbol = property;
            Parameters = parameters.SelectAsArray((p, i, method) => SynthesizedParameterSymbol.Create(method, p.Type, i, RefKind.None, p.Name), (MethodSymbol)this);
        }

        public override string Name { get; }
        public override bool IsStatic { get; }
        public override TypeWithAnnotations ReturnTypeWithAnnotations { get; }
        public override ImmutableArray<ParameterSymbol> Parameters { get; }
        public override Symbol ContainingSymbol => _container;
        public override ImmutableArray<Location> Locations => [_syntax.GetLocation()];
        public override Accessibility DeclaredAccessibility => Accessibility.Public;
        public override MethodKind MethodKind => AssociatedSymbol is null ? MethodKind.Ordinary : MethodKind.PropertyGet;
        public override bool ReturnsVoid => ReturnType.IsVoidType();
        public override RefKind RefKind => RefKind.None;
        public override int Arity => 0;
        public override ImmutableArray<TypeParameterSymbol> TypeParameters => [];
        public override ImmutableArray<TypeWithAnnotations> TypeArgumentsWithAnnotations => [];
        public override ImmutableArray<MethodSymbol> ExplicitInterfaceImplementations => [];
        public override ImmutableArray<CustomModifier> RefCustomModifiers => [];
        public override Symbol? AssociatedSymbol { get; }
        public override FlowAnalysisAnnotations ReturnTypeFlowAnalysisAnnotations => FlowAnalysisAnnotations.None;
        public override ImmutableHashSet<string> ReturnNotNullIfParameterNotNull => [];
        public override bool HidesBaseMethodsByName => false;
        public override bool IsExtensionMethod => false;
        public override bool IsVararg => false;
        public override bool IsAsync => false;
        public override bool IsVirtual => false;
        public override bool IsOverride => false;
        public override bool IsAbstract => false;
        public override bool IsSealed => false;
        public override bool IsExtern => false;
        public override DllImportData? GetDllImportData() => null;
        internal override bool HasSpecialName => false;
        internal override System.Reflection.MethodImplAttributes ImplementationAttributes => default;
        internal override bool RequiresSecurityObject => false;
        internal override bool HasDeclarativeSecurity => false;
        internal override MarshalPseudoCustomAttributeData? ReturnValueMarshallingInformation => null;
        internal override bool GenerateDebugInfo => false;
        internal override Microsoft.Cci.CallingConvention CallingConvention => IsStatic ? Microsoft.Cci.CallingConvention.Default : Microsoft.Cci.CallingConvention.HasThis;
        internal override System.Collections.Generic.IEnumerable<Microsoft.Cci.SecurityAttribute> GetSecurityInformation() => [];
        internal override ImmutableArray<string> GetAppliedConditionalSymbols() => [];
        internal override bool IsMetadataNewSlot(ModuleSymbol? context, bool ignoreInterfaceImplementationChanges = false) => false;
        internal override bool IsMetadataVirtual(ModuleSymbol? context, bool ignoreInterfaceImplementationChanges = false) => false;
        internal override bool IsMetadataFinal => false;
        protected override bool HasSetsRequiredMembersImpl => false;
    }

    /// <summary>
    /// A ghost property of a referenced assembly, whose value is computed. It only has a getter, which is a pure function.
    /// </summary>
    internal sealed class ContractGhostPropertySymbol : PropertySymbol
    {
        private readonly NamedTypeSymbol _container;
        private readonly SyntaxNode _syntax;

        internal ContractGhostPropertySymbol(NamedTypeSymbol container, string name, bool isStatic, TypeWithAnnotations type, SyntaxNode syntax)
        {
            _container = container;
            _syntax = syntax;
            Name = name;
            TypeWithAnnotations = type;
            GetMethod = new ContractGhostMethodSymbol(container, "get_" + name, isStatic, type, [], syntax, this);
        }

        public override string Name { get; }
        public override TypeWithAnnotations TypeWithAnnotations { get; }
        public override MethodSymbol GetMethod { get; }
        public override MethodSymbol? SetMethod => null;
        public override Symbol ContainingSymbol => _container;
        public override ImmutableArray<Location> Locations => [_syntax.GetLocation()];
        public override ImmutableArray<SyntaxReference> DeclaringSyntaxReferences => [];
        public override Accessibility DeclaredAccessibility => Accessibility.Public;
        public override ImmutableArray<ParameterSymbol> Parameters => [];
        public override ImmutableArray<PropertySymbol> ExplicitInterfaceImplementations => [];
        public override ImmutableArray<CustomModifier> RefCustomModifiers => [];
        public override RefKind RefKind => RefKind.None;
        public override bool IsIndexer => false;
        public override bool IsStatic => GetMethod.IsStatic;
        public override bool IsVirtual => false;
        public override bool IsOverride => false;
        public override bool IsAbstract => false;
        public override bool IsSealed => false;
        public override bool IsExtern => false;
        internal override bool IsRequired => false;
        internal override bool HasSpecialName => false;
        internal override bool MustCallMethodsDirectly => false;
        internal override bool HasUnscopedRefAttribute => false;
        internal override ObsoleteAttributeData? ObsoleteAttributeData => null;
        internal override Symbol? AssociatedSymbol => null;
        internal override Microsoft.Cci.CallingConvention CallingConvention => GetMethod.CallingConvention;
        internal override int TryGetOverloadResolutionPriority() => 0;
        internal override RequiresUnsafeMode GetRequiresUnsafeMode(ConsList<FieldSymbol> fieldsBeingBound) => RequiresUnsafeMode.None;
    }

    /// <summary>The field behind an automatic property of a referenced assembly, which the metadata hide.</summary>
    internal sealed class ContractBackingFieldSymbol : SynthesizedFieldSymbolBase
    {
        private readonly PropertySymbol _property;

        /// <param name="isReadOnly">The property has no setter, even a private one, that the metadata do not show.</param>
        internal ContractBackingFieldSymbol(PropertySymbol property, bool isReadOnly)
            : base(property.ContainingType, GeneratedNames.MakeBackingFieldName(property.Name), DeclarationModifiers.Private, isReadOnly, property.IsStatic)
        {
            _property = property;
        }

        internal override bool SuppressDynamicAttribute => true;
        internal override RequiresUnsafeMode GetRequiresUnsafeMode(ConsList<FieldSymbol> fieldsBeingBound) => RequiresUnsafeMode.None;
        public override RefKind RefKind => RefKind.None;
        public override ImmutableArray<CustomModifier> RefCustomModifiers => [];
        public override Symbol AssociatedSymbol => _property;
        internal override TypeWithAnnotations GetFieldType(ConsList<FieldSymbol> fieldsBeingBound) => _property.TypeWithAnnotations;
    }
}
