// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    internal sealed partial class ContractManager
    {
        private readonly Lazy<OutOfBandContracts> _outOfBand;

        /// <summary>
        /// The ghost members that <c>contracts for</c> declarations add to a type.
        /// </summary>
        internal ImmutableArray<Symbol> GetGhostMembers(NamespaceOrTypeSymbol container, string name)
        {
            if (!IsEnabled || container is not NamedTypeSymbol type || !_outOfBand.Value.GhostFields.TryGetValue(type.OriginalDefinition, out var fields))
                return [];

            return fields.WhereAsArray(f => f.Name == name).SelectAsArray(f => (Symbol)f.AsMember(type));
        }

        internal sealed class OutOfBandMember
        {
            public required MethodSymbol Target { get; init; }
            public required ContractModifiers Modifiers { get; init; }
            public required ImmutableHashSet<int> PureParameters { get; init; }
            public required ImmutableArray<(SyntaxList<ContractClauseSyntax> Clauses, Func<SyntaxNode, Binder> Scope)> Clauses { get; init; }
        }

        /// <summary>
        /// The <c>contracts for</c> declarations of the sources, and the ones that the references carry as text.
        /// </summary>
        private sealed class OutOfBandContracts
        {
            private readonly ContractManager _manager;
            private readonly Dictionary<MethodSymbol, OutOfBandMember> _members = new(ReferenceEqualityComparer.Instance);
            private readonly ImmutableArray<Diagnostic> _ownDiagnostics = [];

            // Only used by the constructor, which returns it to its pool.
            private readonly BindingDiagnosticBag _diagnostics = BindingDiagnosticBag.Discarded;

            public Dictionary<NamedTypeSymbol, ImmutableArray<ContractGhostFieldSymbol>> GhostFields { get; } = new(ReferenceEqualityComparer.Instance);

            public IEnumerable<string> GhostMethodNames
                => _members.Values.Where(m => (m.Modifiers & (ContractModifiers.Ghost | ContractModifiers.Lemma)) != 0).Select(m => m.Target.Name);

            public OutOfBandContracts(ContractManager manager)
            {
                _manager = manager;
                if (!manager.IsEnabled)
                    return;

                _diagnostics = BindingDiagnosticBag.GetInstance(withDiagnostics: true, withDependencies: false);
                foreach (var tree in manager.GetReferencedContracts())
                {
                    var scope = manager.CreateScopeOfReferencedContracts(tree);
                    foreach (var declaration in GetDeclarations<ContractsForDeclarationSyntax>(tree.GetRoot()))
                        Bind(declaration, scope);
                }

                foreach (var tree in manager._compilation.SyntaxTrees)
                {
                    foreach (var declaration in GetDeclarations<ContractsForDeclarationSyntax>(tree.GetRoot()))
                        Bind(declaration, manager.GetScope(declaration));
                }

                _ownDiagnostics = _diagnostics.ToReadOnlyAndFree().Diagnostics;
                _diagnostics = BindingDiagnosticBag.Discarded;
            }

            public bool TryGetMember(MethodSymbol method, [NotNullWhen(true)] out OutOfBandMember? member)
                => _members.TryGetValue(method, out member);

            /// <summary>The errors of the declarations of the sources. The ones of the references are reported in their own project.</summary>
            public IEnumerable<Diagnostic> GetDiagnostics()
                => _ownDiagnostics
                    .Concat(_members.Values.SelectMany(m => _manager.GetContract(m.Target).Diagnostics))
                    .Where(d => _manager._compilation.ContainsSyntaxTree(d.Location.SourceTree));

            private void Bind(ContractsForDeclarationSyntax declaration, Binder scope)
            {
                var target = BindTarget(declaration.Type, scope, out var typeParameterNames);
                if (target is null)
                    return;

                var typeScope = new ContractTargetBinder(
                    typeParameterNames.Zip(target.TypeParameters, (name, parameter) => (name, parameter)).ToImmutableDictionary(p => p.name, p => (Symbol)p.parameter),
                    scope);

                // The ghost members first: they are visible from every clause.
                var fields = declaration.Members.OfType<PropertyDeclarationSyntax>()
                    .Where(p => GetModifiers(p.Modifiers).HasFlag(ContractModifiers.Ghost))
                    .Select(p => new ContractGhostFieldSymbol(target, p.Identifier.ValueText, typeScope.BindType(p.Type, _diagnostics), p))
                    .ToImmutableArray();

                if (!fields.IsEmpty)
                    GhostFields[target] = GhostFields.TryGetValue(target, out var existing) ? existing.AddRange(fields) : fields;

                foreach (var member in declaration.Members)
                {
                    if (!BindMember(member, target, new InContainerBinder(target, typeScope)))
                        _diagnostics.Add(VerificationDiagnostic.ContractTargetNotFound, GetNameLocation(member), GetName(member), target);
                }
            }

            /// <summary>
            /// The type arguments of the target are the names that the block gives to its type parameters, so that the target
            /// cannot be bound like an ordinary type.
            /// </summary>
            private NamedTypeSymbol? BindTarget(TypeSyntax syntax, Binder scope, out ImmutableArray<string> typeParameterNames)
            {
                typeParameterNames = [];
                var name = syntax switch { QualifiedNameSyntax q => q.Right, SimpleNameSyntax s => s, _ => null };
                if (name is not GenericNameSyntax generic)
                    return (NamedTypeSymbol?)(scope.BindType(syntax, _diagnostics).Type as NamedTypeSymbol) is { } type && !type.IsErrorType() ? type.OriginalDefinition : null;

                typeParameterNames = generic.TypeArgumentList.Arguments.Select(a => a.ToString()).ToImmutableArray();
                var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
                var lookupResult = LookupResult.GetInstance();
                if (syntax is QualifiedNameSyntax { Left: var left })
                {
                    if (scope.BindNamespaceOrTypeSymbol(left, _diagnostics).NamespaceOrTypeSymbol is { } container)
                        scope.LookupSymbolsSimpleName(lookupResult, container, name.Identifier.ValueText, name.Arity, basesBeingResolved: null, LookupOptions.NamespacesOrTypesOnly, diagnose: false, ref useSiteInfo);
                }
                else
                {
                    scope.LookupSymbolsSimpleName(lookupResult, null, name.Identifier.ValueText, name.Arity, basesBeingResolved: null, LookupOptions.NamespacesOrTypesOnly, diagnose: false, ref useSiteInfo);
                }

                var target = lookupResult.IsSingleViable ? lookupResult.SingleSymbolOrDefault as NamedTypeSymbol : null;
                lookupResult.Free();
                if (target is null)
                    _diagnostics.Add(ErrorCode.ERR_SingleTypeNameNotFound, name.Location, name);

                return target?.OriginalDefinition;
            }

            private bool BindMember(MemberDeclarationSyntax syntax, NamedTypeSymbol target, Binder scope)
            {
                switch (syntax)
                {
                    case MethodDeclarationSyntax method:
                        return addFirstMatch(
                            target.GetMembers(method.Identifier.ValueText).OfType<MethodSymbol>().Where(m => m.MethodKind is MethodKind.Ordinary && m.Arity == method.Arity),
                            method.ParameterList.Parameters, method.TypeParameterList, method.ReturnType, method.ContractClauses);

                    case ConstructorDeclarationSyntax constructor:
                        return constructor.Identifier.ValueText == target.Name
                            && addFirstMatch(target.InstanceConstructors, constructor.ParameterList.Parameters, null, null, constructor.ContractClauses);

                    case PropertyDeclarationSyntax property:
                        return GetModifiers(property.Modifiers).HasFlag(ContractModifiers.Ghost)
                            || addAccessors(target.GetMembers(property.Identifier.ValueText).OfType<PropertySymbol>(), default, property.Type, property.ContractClauses, property.AccessorList);

                    case IndexerDeclarationSyntax indexer:
                        return addAccessors(target.GetMembers().OfType<PropertySymbol>().Where(p => p.IsIndexer), indexer.ParameterList.Parameters, indexer.Type, indexer.ContractClauses, indexer.AccessorList);

                    default:
                        return false;
                }

                bool addFirstMatch(
                    IEnumerable<MethodSymbol> candidates, SeparatedSyntaxList<ParameterSyntax> parameters, TypeParameterListSyntax? typeParameters, TypeSyntax? returnType, SyntaxList<ContractClauseSyntax> clauses)
                {
                    foreach (var candidate in candidates)
                    {
                        var typeNames = typeParameters is null ? [] : typeParameters.Parameters.Select((p, i) => (p.Identifier.ValueText, (Symbol)candidate.TypeParameters[i]));
                        var typeScope = new ContractTargetBinder(typeNames.ToImmutableDictionary(p => p.ValueText, p => p.Item2), scope);
                        if (hasSignature(candidate, parameters, returnType, typeScope))
                        {
                            add(candidate, parameters, GetModifiers(syntax.Modifiers), typeScope, [clauses]);
                            return true;
                        }
                    }

                    return false;
                }

                bool addAccessors(
                    IEnumerable<PropertySymbol> candidates, SeparatedSyntaxList<ParameterSyntax> parameters, TypeSyntax type, SyntaxList<ContractClauseSyntax> clauses, AccessorListSyntax? accessors)
                {
                    foreach (var candidate in candidates)
                    {
                        // Every accessor that is written must exist.
                        var targets = (accessors?.Accessors ?? default).Select(a => (Syntax: a, Method: a.IsKind(SyntaxKind.GetAccessorDeclaration) ? candidate.GetMethod : candidate.SetMethod)).ToImmutableArray();
                        if (targets.IsEmpty || targets.Any(t => t.Method is null) || candidate.GetMethod is { } getter && !hasSignature(getter, parameters, type, scope))
                            continue;

                        foreach (var (accessor, method) in targets)
                        {
                            // Reading a property of a library has no effect, or the contract says what it modifies.
                            bool isPure = method == (object?)candidate.GetMethod && !accessor.ContractClauses.Any(SyntaxKind.ModifiesClause);
                            add(method!, parameters, GetModifiers(syntax.Modifiers) | GetModifiers(accessor.Modifiers) | (isPure ? ContractModifiers.Pure : 0), scope, [clauses, accessor.ContractClauses]);
                        }

                        return true;
                    }

                    return false;
                }

                bool hasSignature(MethodSymbol candidate, SeparatedSyntaxList<ParameterSyntax> parameters, TypeSyntax? returnType, Binder typeScope)
                    => candidate.ParameterCount == parameters.Count
                        && parameters.Zip(candidate.Parameters, (syntax, symbol) => (syntax, symbol)).All(p => p.syntax.Type is { } type && isSameType(type, p.symbol.Type, typeScope))
                        && (returnType is null || isSameType(returnType, candidate.ReturnType, typeScope));

                bool isSameType(TypeSyntax syntax, TypeSymbol type, Binder typeScope)
                    => typeScope.BindType(syntax, BindingDiagnosticBag.Discarded).Type.Equals(type, TypeCompareKind.AllIgnoreOptions);

                void add(MethodSymbol method, SeparatedSyntaxList<ParameterSyntax> parameters, ContractModifiers modifiers, Binder typeScope, SyntaxList<ContractClauseSyntax>[] clauses)
                {
                    // The contract may rename the parameters.
                    var names = parameters.Select((p, i) => (p.Identifier.ValueText, (Symbol)method.Parameters[i])).ToImmutableDictionary(p => p.ValueText, p => p.Item2);
                    Func<SyntaxNode, Binder> memberScope = _ => new ContractTargetBinder(names, new InMethodBinder(method, typeScope));
                    if (!_members.TryAdd(method, new OutOfBandMember
                    {
                        Target = method,
                        Modifiers = modifiers,
                        PureParameters = parameters.Select((p, i) => (p, i)).Where(p => GetModifiers(p.p.Modifiers).HasFlag(ContractModifiers.Pure)).Select(p => p.i).ToImmutableHashSet(),
                        Clauses = clauses.Select(c => (c, memberScope)).ToImmutableArray(),
                    }))
                    {
                        // Two contracts would be assumed together, although nothing says that they are compatible.
                        _diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, GetNameLocation(syntax), $"'{method.ToDisplayString()}' already has a contract");
                    }
                }
            }

            private static string GetName(MemberDeclarationSyntax member) => GetNameToken(member).ValueText;

            private static Location GetNameLocation(MemberDeclarationSyntax member) => GetNameToken(member).GetLocation();

            private static SyntaxToken GetNameToken(MemberDeclarationSyntax member) => member switch
            {
                MethodDeclarationSyntax m => m.Identifier,
                ConstructorDeclarationSyntax c => c.Identifier,
                PropertyDeclarationSyntax p => p.Identifier,
                IndexerDeclarationSyntax i => i.ThisKeyword,
                _ => member.GetFirstToken(),
            };
        }

        /// <summary>The contracts that the referenced assemblies carry, as source text in an assembly attribute.</summary>
        private IEnumerable<SyntaxTree> GetReferencedContracts()
        {
            var options = ((CSharpParseOptions)_compilation.SyntaxTrees[0].Options);
            foreach (var assembly in _compilation.SourceModule.ReferencedAssemblySymbols)
            {
                // Only the assemblies that know the attribute can use it: the other ones are not decoded.
                if (assembly.Name != PreludeNamespace && !assembly.Modules.Any(m => m.ReferencedAssemblies.Any(a => a.Name == PreludeNamespace)))
                    continue;

                foreach (var attribute in assembly.GetAttributes())
                {
                    if (IsPreludeType(attribute.AttributeClass, "ContractSourceAttribute") && attribute.CommonConstructorArguments is [{ ValueInternal: string text }])
                        yield return CSharpSyntaxTree.ParseText(text, options, path: assembly.Name + ".contracts.cs");
                }
            }
        }

        /// <summary>
        /// These trees do not belong to the compilation. Their names are resolved from the global namespace, from their own
        /// <c>using</c> directives, and from the prelude.
        /// </summary>
        private Binder CreateScopeOfReferencedContracts(SyntaxTree tree)
        {
            var binder = new InContainerBinder(_compilation.GlobalNamespace, new BuckStopsHereBinder(_compilation, associatedFileIdentifier: null));
            var usings = tree.GetCompilationUnitRoot().Usings
                .Select(u => binder.BindNamespaceOrTypeSymbol(u.NamespaceOrType, BindingDiagnosticBag.Discarded).NamespaceOrTypeSymbol)
                .Concat([GetType(PreludeNamespace + ".ContractFunctions"), GetType(PreludeNamespace + ".ContractFunctions").ContainingNamespace])
                .Where(s => s is object and not ErrorTypeSymbol)
                .Select(s => new NamespaceOrTypeAndUsingDirective(s!, usingDirective: null, dependencies: default))
                .ToImmutableArray();

            return new InContainerBinder(_compilation.GlobalNamespace, WithUsingNamespacesAndTypesBinder.Create(usings, binder));
        }
    }
}
