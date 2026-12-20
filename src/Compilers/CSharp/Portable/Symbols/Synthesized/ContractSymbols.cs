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

        internal ContractGhostFieldSymbol(NamedTypeSymbol containingType, string name, TypeWithAnnotations type, SyntaxNode syntax)
            : base(containingType, name, DeclarationModifiers.Public, isReadOnly: true, isStatic: false)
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
}
