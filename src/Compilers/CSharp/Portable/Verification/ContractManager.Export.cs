// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    internal sealed partial class ContractManager
    {
        /// <summary>The attributes that carry the contracts of the compilation in the metadata of its assembly.</summary>
        internal IEnumerable<SynthesizedAttributeData> GetContractAttributes()
        {
            if (!IsEnabled || GetType(PreludeNamespace + ".ContractSourceAttribute") is not { TypeKind: TypeKind.Class, InstanceConstructors: [var constructor] })
                yield break;

            var text = _compilation.GetSpecialType(SpecialType.System_String);
            foreach (var contracts in GetExportedContracts())
                yield return SynthesizedAttributeData.Create(_compilation, constructor, [new TypedConstant(text, TypedConstantKind.Primitive, contracts)], namedArguments: []);
        }

        /// <summary>
        /// The contracts that the other assemblies can read: one source text for each file, made of <c>contracts for</c>
        /// declarations. The bodies of the functions and the conditions of the invariants stay hidden.
        /// </summary>
        internal IEnumerable<string> GetExportedContracts()
        {
            if (!IsEnabled)
                yield break;

            var globalUsings = _compilation.SyntaxTrees.SelectMany(t => t.GetCompilationUnitRoot().Usings).Where(u => u.GlobalKeyword.RawKind != 0).ToImmutableArray();
            foreach (var tree in _compilation.SyntaxTrees)
            {
                var writer = new ContractWriter(this, tree);
                if (writer.WriteAll(globalUsings) is { } text)
                    yield return text;
            }
        }
    }

    /// <summary>Writes the contracts of a file for the assemblies that will use the compiled code.</summary>
    internal sealed class ContractWriter
    {
        // What a declaration of the specification language cannot say. These names are only read in the references.

        /// <summary>On a block: the compiler has written it, for a type of the source.</summary>
        internal const string Declared = "Declared";

        /// <summary>On a block: the constructors give a value to every field.</summary>
        internal const string Verified = "Verified";

        /// <summary>On a block: the type is a datatype, or one of its constructors. The arguments are the names of its components.</summary>
        internal const string Datatype = "Datatype";

        /// <summary>On a block: the type is a <c>union</c> declaration that the verifier supports, and not a custom union.</summary>
        internal const string Union = "Union";

        /// <summary>On a property: it is automatic.</summary>
        internal const string Stored = "Stored";

        /// <summary>On a ghost property: it is a function, and not a part of the state of the object.</summary>
        internal const string Computed = "Computed";

        /// <summary>On a member: it can call a member that another assembly overrides.</summary>
        internal const string CallsOverridable = "CallsOverridable";

        /// <summary>On a method: it yields its elements, that its contract calls <c>result</c>.</summary>
        internal const string Iterator = "Iterator";

        internal static AttributeSyntax? GetMark(MemberDeclarationSyntax member, string name)
            => member.AttributeLists.SelectMany(l => l.Attributes).FirstOrDefault(a => a.Name.ToString() == name);

        internal static bool HasMark(MemberDeclarationSyntax member, string name) => GetMark(member, name) is object;

        private readonly ContractManager _contracts;
        private readonly SyntaxTree _tree;
        private readonly SemanticModel _model;
        private readonly StringBuilder _text = new();

        internal ContractWriter(ContractManager contracts, SyntaxTree tree)
        {
            _contracts = contracts;
            _tree = tree;
            _model = contracts.GetSemanticModel(tree);
        }

        /// <summary>The text, or null when the file has no contract that another assembly can use.</summary>
        internal string? WriteAll(ImmutableArray<UsingDirectiveSyntax> globalUsings)
        {
            var root = _tree.GetCompilationUnitRoot();
            WriteMembers(root.Members);
            if (_text.Length == 0)
                return null;

            return string.Concat(globalUsings.Concat(root.Usings.Where(u => u.GlobalKeyword.RawKind == 0)).Select(GetUsing).Distinct()) + _text;
        }

        private static string GetUsing(UsingDirectiveSyntax directive) => GetText(directive.DescendantTokens().Where(t => t != directive.GlobalKeyword)) + "\n";

        /// <summary>The source, without its comments, its line breaks and its directives.</summary>
        private static string GetText(IEnumerable<SyntaxToken> tokens)
        {
            var result = new StringBuilder();
            foreach (var token in tokens)
            {
                if (result.Length > 0 && token.HasLeadingTrivia && result[^1] != ' ')
                    result.Append(' ');

                result.Append(token.Text);
                if (token.HasTrailingTrivia)
                    result.Append(' ');
            }

            return result.ToString().TrimEnd(' ');
        }

        private static string GetText(SyntaxNode node) => GetText(node.DescendantTokens());

        private void WriteMembers(SyntaxList<MemberDeclarationSyntax> members)
        {
            foreach (var member in members)
            {
                switch (member)
                {
                    case BaseNamespaceDeclarationSyntax container:
                        int start = _text.Length;
                        WriteMembers(container.Members);
                        if (_text.Length > start)
                        {
                            _text.Insert(start, $"namespace {GetText(container.Name)} {{\n{string.Concat(container.Usings.Select(GetUsing))}");
                            _text.Append("}\n");
                        }

                        break;

                    case SubsetTypeDeclarationSyntax or ContractsForDeclarationSyntax:
                        // The marks belong to the compiler.
                        _text.Append(GetText(member.DescendantTokens().Where(t => !member.AttributeLists.FullSpan.Contains(t.Span) || member.AttributeLists.Count == 0))).Append('\n');
                        break;

                    case TypeDeclarationSyntax type and not ExtensionBlockDeclarationSyntax:
                        if (_model.GetDeclaredSymbol(type) is { } symbol && symbol.GetSymbol() is NamedTypeSymbol named)
                            WriteType(named, type);

                        break;
                }
            }
        }

        private void WriteType(NamedTypeSymbol type, TypeDeclarationSyntax syntax)
        {
            if (!AccessCheck.IsEffectivelyPublicOrInternal(type, out _))
                return;

            var content = new StringBuilder();
            if (_contracts.HasDeclaredInvariant(type))
                content.Append("invariant true;\n");

            var datatype = GetDatatypeMark(type) + (_contracts.IsUnionDeclaration(type) && !_contracts.GetUnionCases(type).IsDefault ? $"[{Union}] " : "");
            foreach (var member in type.GetMembers())
            {
                // A partial type has several declarations, and the members that the compiler writes belong to the first one.
                bool isHere = member.DeclaringSyntaxReferences.IsEmpty || member.IsImplicitlyDeclared
                    ? type.DeclaringSyntaxReferences[0].GetSyntax() == syntax
                    : member.DeclaringSyntaxReferences[0].SyntaxTree == _tree && syntax.Span.Contains(member.DeclaringSyntaxReferences[0].Span);
                if (isHere && member is FieldSymbol or PropertySymbol or MethodSymbol && AccessCheck.IsEffectivelyPublicOrInternal(member, out _))
                {
                    var text = member switch
                    {
                        FieldSymbol field => GetField(field),
                        PropertySymbol property => GetProperty(property),
                        _ => GetMethod((MethodSymbol)member, isDatatype: datatype.Length > 0),
                    };
                    if (text is object)
                        content.Append(text).Append('\n');
                }
            }

            var verified = type.InstanceConstructors is [var constructor, ..] && _contracts.IsVerified(constructor) ? $"[{Verified}] " : "";
            if (content.Length + datatype.Length + verified.Length > 0)
            {
                var names = syntax.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Reverse()
                    .Select(t => t.Identifier.Text + (t.TypeParameterList is { } list ? $"<{string.Join(", ", list.Parameters.Select(p => p.Identifier.Text))}>" : ""));
                _text.Append($"[{Declared}] {verified}{datatype}contracts for {string.Join(".", names)} {{\n{content}}}\n");
            }

            WriteMembers(syntax.Members);
        }

        /// <summary>
        /// A datatype must be complete for its users too: every constructor is visible, and the program does not replace the
        /// deconstruction that the compiler writes.
        /// </summary>
        private string GetDatatypeMark(NamedTypeSymbol type)
        {
            if (_contracts.GetDatatype(type) is not { } root
                || !ContractManager.GetConstructors(root).All(c => c.DeclaredAccessibility == Accessibility.Public && c.GetMembers(WellKnownMemberNames.DeconstructMethodName).All(m => m is SynthesizedRecordDeconstruct)))
            {
                return "";
            }

            return $"[{Datatype}({string.Join(", ", _contracts.GetComponents(type).Select(c => $"\"{c.Name}\""))})] ";
        }

        private string? GetField(FieldSymbol field)
        {
            if (field.AssociatedSymbol is object || GetTypeText(field) is not { } type)
                return null;

            if (_contracts.IsDeclaredGhost(field))
                return $"ghost {GetStatic(field)}{type} {field.Name} {{ get; }}";

            var modifiers = GetModifiers(field);
            return modifiers.Length > 0 || _contracts.GetSubsetType(field) is object ? $"{modifiers}{GetStatic(field)}{type} {field.Name};" : null;
        }

        private string? GetProperty(PropertySymbol property)
        {
            if (property.IsExplicitInterfaceImplementation() || GetTypeText(property) is not { } type)
                return null;

            bool isGhost = _contracts.IsGhost(property);
            bool isStored = _contracts.GetStoredField(property) is object;
            if (isStored)
            {
                var set = property.SetMethod is null ? "" : property.SetMethod.IsInitOnly ? " init;" : " set;";
                return isGhost ? $"ghost {GetStatic(property)}{type} {property.Name} {{ get; }}" : $"[{Stored}] {GetModifiers(property)}{GetStatic(property)}{type} {property.Name} {{ get;{set} }}";
            }

            var accessors = string.Concat(new[] { property.GetMethod, property.SetMethod }.Select(a => getAccessor(a)));
            if (accessors.Length == 0)
                return null;

            // The modifiers and the marks apply to both accessors.
            var marks = (isGhost ? $"[{Computed}] " : "") + (new[] { property.GetMethod, property.SetMethod }.Any(a => a is object && _contracts.CallsOverridable(a)) ? $"[{CallsOverridable}] " : "");
            var name = property.IsIndexer ? $"this[{GetParameters((GetSyntax(property) as IndexerDeclarationSyntax)!.ParameterList.Parameters)}]" : property.Name;
            return $"{marks}{(isGhost && !_contracts.IsDeclaredGhost(property) ? "ghost " : "")}{GetModifiers(property)}{GetStatic(property)}{type} {name} {{{accessors} }}";

            string? getAccessor(MethodSymbol? accessor)
                => accessor is null || !_contracts.GetContract(accessor).IsSpecified || !AccessCheck.IsEffectivelyPublicOrInternal(accessor, out _) ? null
                    : $" {(accessor.MethodKind == MethodKind.PropertyGet ? "get" : accessor.IsInitOnly ? "init" : "set")}{GetClauses(accessor)};";
        }

        private string? GetMethod(MethodSymbol method, bool isDatatype)
        {
            if (!_contracts.GetContract(method).IsSpecified)
                return null;

            var mark = (_contracts.CallsOverridable(method) ? $"[{CallsOverridable}] " : "") + (_contracts.IsIteratorMethod(method) ? $"[{Iterator}] " : "");
            switch (method.MethodKind)
            {
                case MethodKind.Constructor when !isDatatype:
                    var parameters = GetSyntax(method) switch
                    {
                        ConstructorDeclarationSyntax c => c.ParameterList,
                        TypeDeclarationSyntax t when method is SynthesizedPrimaryConstructor => t.ParameterList,
                        _ => null,
                    };
                    return parameters is null && method.ParameterCount > 0 ? null
                        : $"{mark}{method.ContainingType.Name}({GetParameters(parameters?.Parameters ?? default)}){GetClauses(method)};";

                case MethodKind.Ordinary when GetSyntax(method) is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: null } syntax:
                    var typeParameters = syntax.TypeParameterList is { } list ? $"<{string.Join(", ", list.Parameters.Select(p => p.Identifier.Text))}>" : "";
                    var ghost = _contracts.IsGhost(method) && !_contracts.IsDeclaredGhost(method) ? "ghost " : "";
                    return $"{mark}{ghost}{GetModifiers(method)}{GetStatic(method)}{GetText(syntax.ReturnType)} {syntax.Identifier.Text}{typeParameters}({GetParameters(syntax.ParameterList.Parameters)}){GetClauses(method)};";

                default:
                    return null;
            }
        }

        private static SyntaxNode? GetSyntax(Symbol symbol) => symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();

        private static string? GetTypeText(Symbol symbol) => ContractManager.GetTypeSyntax(symbol) is { } type ? GetText(type) : null;

        private static string GetStatic(Symbol symbol) => symbol.IsStatic ? "static " : "";

        private string GetModifiers(Symbol symbol)
        {
            var modifiers = _contracts.GetModifiers(symbol);
            return ((modifiers & ContractModifiers.Pure) != 0 ? "pure " : "")
                + ((modifiers & ContractModifiers.Ghost) != 0 ? "ghost " : "")
                + ((modifiers & ContractModifiers.Lemma) != 0 ? "lemma " : "")
                + ((modifiers & ContractModifiers.Opaque) != 0 ? "opaque " : "")
                + ((modifiers & ContractModifiers.Owned) != 0 ? "owned " : "");
        }

        private static string GetParameters(SeparatedSyntaxList<ParameterSyntax> parameters)
            => string.Join(", ", parameters.Select(p => string.Concat(
                p.Modifiers.Where(m => m.Kind() is not (SyntaxKind.ThisKeyword or SyntaxKind.ScopedKeyword or SyntaxKind.ParamsKeyword)).Select(m => m.Text + " ")) + (p.Type is null ? "" : GetText(p.Type)) + " " + p.Identifier.Text));

        /// <summary>The measure of a recursion only matters to the members that take part in it.</summary>
        private string GetClauses(MethodSymbol method)
            => string.Concat(_contracts.GetClauses(method)
                .SelectMany(c => c.Clauses)
                .Where(c => c is not DecreasesClauseSyntax { AsteriskToken.RawKind: 0 } || _contracts.CallsOverridable(method))
                .Select(c => " " + GetText(c)));
    }
}
