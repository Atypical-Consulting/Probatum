// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Symbols.Retargeting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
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
            if (!IsEnabled || container is not NamedTypeSymbol type || !_outOfBand.Value.GhostMembers.TryGetValue(type.OriginalDefinition, out var members))
                return [];

            return members.WhereAsArray(m => m.Name == name).SelectAsArray(m => m.SymbolAsMember(type));
        }

        internal sealed class OutOfBandMember
        {
            public required MethodSymbol Target { get; init; }
            public required ContractModifiers Modifiers { get; init; }
            public required ImmutableHashSet<int> PureParameters { get; init; }

            /// <summary>The member can call a virtual member, that another assembly can override.</summary>
            public required bool CallsOverridable { get; init; }

            /// <summary>The body of the member yields its elements. The metadata of a reference assembly do not say it.</summary>
            public required bool IsIterator { get; init; }

            /// <summary>The contract comes from the prelude: the one of a project or of a package replaces it.</summary>
            public required bool IsDefault { get; init; }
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

            public Dictionary<NamedTypeSymbol, ImmutableArray<Symbol>> GhostMembers { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The types of the members and of the parameters as they are written: they can be subset types.</summary>
            public Dictionary<Symbol, TypeSyntax> Types { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The modifiers of the fields and of the properties.</summary>
            public Dictionary<Symbol, ContractModifiers> Modifiers { get; } = new(ReferenceEqualityComparer.Instance);

            // What the references say of their own types.

            /// <summary>The classes that have an invariant, whose content is hidden.</summary>
            public HashSet<NamedTypeSymbol> InvariantTypes { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The types whose constructors give a value to every field.</summary>
            public HashSet<NamedTypeSymbol> InitializedTypes { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The datatypes and their constructors, with the names of their components.</summary>
            public Dictionary<NamedTypeSymbol, ImmutableArray<string>> Datatypes { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The <c>union</c> declarations, that the metadata do not tell from the custom unions.</summary>
            public HashSet<NamedTypeSymbol> Unions { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>The automatic properties.</summary>
            public Dictionary<PropertySymbol, FieldSymbol> StoredProperties { get; } = new(ReferenceEqualityComparer.Instance);

            public IEnumerable<string> GhostMethodNames
                => _members.Values.Where(m => (m.Modifiers & (ContractModifiers.Ghost | ContractModifiers.Lemma)) != 0).Select(m => m.Target.Name);

            public OutOfBandContracts(ContractManager manager)
            {
                _manager = manager;
                if (!manager.IsEnabled)
                    return;

                _diagnostics = BindingDiagnosticBag.GetInstance(withDiagnostics: true, withDependencies: false);
                foreach (var tree in manager._referencedContracts.Value)
                {
                    foreach (var declaration in GetDeclarations<ContractsForDeclarationSyntax>(tree.GetRoot()))
                        Bind(declaration, manager.GetScope(declaration));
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

                // The last name wins: a nested type can hide the type parameters of the types around it.
                var typeParameters = ImmutableDictionary.CreateBuilder<string, Symbol>();
                foreach (var (name, parameter) in typeParameterNames.Zip(target.GetAllTypeParameters(), (name, parameter) => (name, parameter)))
                    typeParameters[name] = parameter;

                Binder typeScope = new ContractTargetBinder(typeParameters.ToImmutable(), scope);
                for (var containers = getContainers(target); !containers.IsEmpty; containers = containers.Pop())
                    typeScope = new InContainerBinder(containers.Peek(), typeScope);

                // A block that the compiler has written says what its own source says.
                bool isWritten = !_manager._compilation.ContainsSyntaxTree(declaration.SyntaxTree) && ContractWriter.HasMark(declaration, ContractWriter.Declared);
                if (isWritten)
                {
                    if (ContractWriter.HasMark(declaration, ContractWriter.Verified))
                        InitializedTypes.Add(target);

                    if (ContractWriter.GetMark(declaration, ContractWriter.Datatype) is { } datatype)
                        Datatypes[target] = (datatype.ArgumentList?.Arguments ?? default).Select(a => ((LiteralExpressionSyntax)a.Expression).Token.ValueText).ToImmutableArray();

                    if (ContractWriter.HasMark(declaration, ContractWriter.Union))
                        Unions.Add(target);
                }

                // The ghost members first: they are visible from every clause.
                var ghostMembers = (GhostMembers.TryGetValue(target, out var existing) ? existing : []).ToBuilder();
                foreach (var member in declaration.Members)
                {
                    if (CreateGhostMember(member, target, typeScope, isWritten) is { } ghost && target.GetMembers(ghost.Name).IsEmpty && !ghostMembers.Any(m => m.Name == ghost.Name && (m is not MethodSymbol || ghost is not MethodSymbol)))
                        ghostMembers.Add(ghost);
                }

                GhostMembers[target] = ghostMembers.ToImmutable();
                foreach (var member in declaration.Members)
                {
                    if (!BindMember(member, target, typeScope, isWritten))
                        _diagnostics.Add(VerificationDiagnostic.ContractTargetNotFound, GetNameLocation(member), GetName(member), target);
                }

                static ImmutableStack<NamedTypeSymbol> getContainers(NamedTypeSymbol type)
                {
                    var result = ImmutableStack<NamedTypeSymbol>.Empty;
                    for (var current = type; current is object; current = current.ContainingType)
                        result = result.Push(current);

                    return result;
                }
            }

            private Symbol? CreateGhostMember(MemberDeclarationSyntax member, NamedTypeSymbol target, Binder scope, bool isWritten)
            {
                if ((GetModifiers(member.Modifiers) & (ContractModifiers.Ghost | ContractModifiers.Lemma)) == 0)
                    return null;

                bool isStatic = member.Modifiers.Any(SyntaxKind.StaticKeyword);
                return member switch
                {
                    PropertyDeclarationSyntax p when isWritten && ContractWriter.HasMark(p, ContractWriter.Computed)
                        => new ContractGhostPropertySymbol(target, p.Identifier.ValueText, isStatic, scope.BindType(p.Type, _diagnostics), p),
                    PropertyDeclarationSyntax p => new ContractGhostFieldSymbol(target, p.Identifier.ValueText, isStatic, scope.BindType(p.Type, _diagnostics), p),
                    MethodDeclarationSyntax { Arity: 0 } m => new ContractGhostMethodSymbol(
                        target, m.Identifier.ValueText, isStatic, scope.BindType(m.ReturnType, _diagnostics),
                        m.ParameterList.Parameters.Select(p => (p.Identifier.ValueText, scope.BindType(p.Type!, _diagnostics))).ToImmutableArray(), m),
                    _ => null,
                };
            }

            /// <summary>
            /// The type arguments of the target are the names that the block gives to its type parameters, so that the target
            /// cannot be bound like an ordinary type.
            /// </summary>
            private NamedTypeSymbol? BindTarget(TypeSyntax syntax, Binder scope, out ImmutableArray<string> typeParameterNames)
            {
                typeParameterNames = [];
                var name = syntax switch { QualifiedNameSyntax q => q.Right, SimpleNameSyntax s => s, _ => null };
                if (syntax is QualifiedNameSyntax { Left: var outer } && outer.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any())
                {
                    var container = BindTarget(outer, scope, out typeParameterNames);
                    var nested = container?.GetTypeMembers(name!.Identifier.ValueText, name.Arity) ?? [];
                    if (container is object && nested.IsEmpty)
                        _diagnostics.Add(ErrorCode.ERR_SingleTypeNameNotFound, name!.Location, name);

                    if (name is GenericNameSyntax nestedName)
                        typeParameterNames = typeParameterNames.AddRange(nestedName.TypeArgumentList.Arguments.Select(a => a.ToString()));

                    return nested.IsEmpty ? null : nested[0].OriginalDefinition;
                }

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

            private bool BindMember(MemberDeclarationSyntax syntax, NamedTypeSymbol target, Binder scope, bool isWritten)
            {
                switch (syntax)
                {
                    case MethodDeclarationSyntax method:
                        return addFirstMatch(
                            target.GetMembers(method.Identifier.ValueText).Concat(GhostMembers[target].Where(m => m.Name == method.Identifier.ValueText)).OfType<MethodSymbol>().Where(m => m.MethodKind is MethodKind.Ordinary && m.Arity == method.Arity),
                            method.ParameterList.Parameters, method.TypeParameterList, method.ReturnType, method.ContractClauses);

                    case ConstructorDeclarationSyntax constructor:
                        return constructor.Identifier.ValueText == target.Name
                            && addFirstMatch(target.InstanceConstructors, constructor.ParameterList.Parameters, null, null, constructor.ContractClauses);

                    case PropertyDeclarationSyntax property:
                        if (isWritten && ContractWriter.HasMark(property, ContractWriter.Stored))
                            return addStoredProperty(property);

                        if ((GetModifiers(property.Modifiers) & ContractModifiers.Ghost) != 0)
                        {
                            // The project that another one reads from its sources still has its ghost members.
                            var name = property.Identifier.ValueText;
                            var ghost = GhostMembers[target].FirstOrDefault(m => m.Name == name) ?? target.GetMembers(name).FirstOrDefault();
                            if (ghost is null || !isWritten)
                                return true;

                            setType(ghost, property.Type);
                            Modifiers[ghost] = GetModifiers(property.Modifiers);
                            return ghost is not PropertySymbol computed
                                || (ContractWriter.HasMark(property, ContractWriter.Computed) ? addAccessors([computed], default, property.Type, default, property.AccessorList) : addStoredProperty(property));
                        }

                        return addAccessors(target.GetMembers(property.Identifier.ValueText).OfType<PropertySymbol>(), default, property.Type, property.ContractClauses, property.AccessorList);

                    case IndexerDeclarationSyntax indexer:
                        return addAccessors(target.GetMembers().OfType<PropertySymbol>().Where(p => p.IsIndexer), indexer.ParameterList.Parameters, indexer.Type, indexer.ContractClauses, indexer.AccessorList);

                    case FieldDeclarationSyntax field:
                        if (!isWritten || target.GetMembers(field.Declaration.Variables[0].Identifier.ValueText).OfType<FieldSymbol>().SingleOrDefault() is not { } symbol)
                            return false;

                        setType(symbol, field.Declaration.Type);
                        Modifiers[symbol] = GetModifiers(field.Modifiers);
                        return true;

                    // Only the compiler writes it: the condition of a library would never be proved.
                    case InvariantDeclarationSyntax when isWritten:
                        InvariantTypes.Add(target);
                        return true;

                    default:
                        return false;
                }

                // A subset type is only known once its name is bound.
                void setType(Symbol symbol, TypeSyntax type)
                {
                    scope.BindType(type, BindingDiagnosticBag.Discarded);
                    Types[symbol] = type;
                }

                bool addStoredProperty(PropertyDeclarationSyntax property)
                {
                    if (target.GetMembers(property.Identifier.ValueText).OfType<PropertySymbol>().SingleOrDefault() is not { } symbol)
                        return false;

                    // The text of a ghost property never has a setter.
                    bool isGhost = (GetModifiers(property.Modifiers) & ContractModifiers.Ghost) != 0;
                    StoredProperties[symbol] = new ContractBackingFieldSymbol(symbol, isReadOnly: !isGhost && !property.AccessorList!.Accessors.Any(SyntaxKind.SetAccessorDeclaration));
                    setType(symbol, property.Type);
                    Modifiers[symbol] = GetModifiers(property.Modifiers);
                    foreach (var accessor in new[] { symbol.GetMethod, symbol.SetMethod })
                    {
                        if (accessor is object)
                            add(accessor, default, property.Type, accessor.MethodKind == MethodKind.PropertyGet ? ContractModifiers.Pure : 0, scope, []);
                    }

                    return true;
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
                            add(candidate, parameters, returnType, GetModifiers(syntax.Modifiers), typeScope, [clauses]);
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
                            bool isPure = !isWritten && method == (object?)candidate.GetMethod && !accessor.ContractClauses.Any(SyntaxKind.ModifiesClause);
                            add(method!, parameters, type, GetModifiers(syntax.Modifiers) | GetModifiers(accessor.Modifiers) | (isPure ? ContractModifiers.Pure : 0), scope, [clauses, accessor.ContractClauses]);
                        }

                        setType(candidate, type);
                        Modifiers[candidate] = GetModifiers(syntax.Modifiers);
                        return true;
                    }

                    return false;
                }

                bool hasSignature(MethodSymbol candidate, SeparatedSyntaxList<ParameterSyntax> parameters, TypeSyntax? returnType, Binder typeScope)
                    => candidate.ParameterCount == parameters.Count
                        && parameters.Zip(candidate.Parameters, (syntax, symbol) => (syntax, symbol)).All(p => p.syntax.Type is { } type && isSameType(type, p.symbol.Type, typeScope) && isSameRefKind(p.syntax, p.symbol))
                        && (returnType is null || isSameType(returnType, candidate.ReturnType, typeScope));

                bool isSameType(TypeSyntax syntax, TypeSymbol type, Binder typeScope)
                    => typeScope.BindType(syntax, BindingDiagnosticBag.Discarded).Type.Equals(type, TypeCompareKind.AllIgnoreOptions);

                static bool isSameRefKind(ParameterSyntax syntax, ParameterSymbol symbol)
                    => symbol.RefKind switch
                    {
                        RefKind.None => !syntax.Modifiers.Any(SyntaxKind.RefKeyword) && !syntax.Modifiers.Any(SyntaxKind.OutKeyword) && !syntax.Modifiers.Any(SyntaxKind.InKeyword),
                        RefKind.Ref => syntax.Modifiers.Any(SyntaxKind.RefKeyword) && !syntax.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
                        RefKind.Out => syntax.Modifiers.Any(SyntaxKind.OutKeyword),
                        // The modifier can be omitted at the call too.
                        _ => !syntax.Modifiers.Any(SyntaxKind.OutKeyword),
                    };

                void add(MethodSymbol method, SeparatedSyntaxList<ParameterSyntax> parameters, TypeSyntax? returnType, ContractModifiers modifiers, Binder typeScope, SyntaxList<ContractClauseSyntax>[] clauses)
                {
                    // The contract may rename the parameters.
                    var names = parameters.Select((p, i) => (p.Identifier.ValueText, (Symbol)method.Parameters[i])).ToImmutableDictionary(p => p.ValueText, p => p.Item2);
                    Func<SyntaxNode, Binder> memberScope = _ => new ContractTargetBinder(names, new InMethodBinder(method, typeScope));
                    bool isDefault = syntax.SyntaxTree.FilePath == GetReferencedPath(PreludeNamespace);
                    if (_members.TryGetValue(method, out var known) && known.IsDefault != isDefault)
                    {
                        if (isDefault)
                            return;

                        _members.Remove(method);
                    }

                    if (!_members.TryAdd(method, new OutOfBandMember
                    {
                        Target = method,
                        Modifiers = modifiers,
                        PureParameters = parameters.Select((p, i) => (p, i)).Where(p => (GetModifiers(p.p.Modifiers) & ContractModifiers.Pure) != 0).Select(p => p.i).ToImmutableHashSet(),
                        Clauses = clauses.Select(c => (c, memberScope)).ToImmutableArray(),
                        CallsOverridable = isWritten && ContractWriter.HasMark(syntax, ContractWriter.CallsOverridable),
                        IsIterator = isWritten && ContractWriter.HasMark(syntax, ContractWriter.Iterator),
                        IsDefault = isDefault,
                    }))
                    {
                        // Two contracts would be assumed together, although nothing says that they are compatible.
                        _diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, GetNameLocation(syntax), $"'{method.ToDisplayString()}' already has a contract");
                        return;
                    }

                    if (returnType is object)
                        Types[method] = returnType;

                    foreach (var parameter in method.Parameters)
                    {
                        // The last parameter of a setter is the value of the property.
                        if ((parameter.Ordinal < parameters.Count ? parameters[parameter.Ordinal].Type : returnType) is { } type)
                            Types[parameter] = type;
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

        private readonly Lazy<ImmutableArray<SyntaxTree>> _referencedContracts;

        private static string GetReferencedPath(string assembly) => assembly + ".contracts.cs";

        /// <summary>The contracts that the referenced assemblies carry, as source text in an assembly attribute.</summary>
        private IEnumerable<SyntaxTree> GetReferencedContracts()
        {
            if (!IsEnabled)
                yield break;

            var options = ((CSharpParseOptions)_compilation.SyntaxTrees[0].Options);
            foreach (var assembly in _compilation.SourceModule.ReferencedAssemblySymbols)
            {
                // A project of the same solution is not compiled yet.
                if ((assembly is RetargetingAssemblySymbol retargeting ? retargeting.UnderlyingAssembly : assembly as SourceAssemblySymbol) is { } source)
                {
                    foreach (var text in source.DeclaringCompilation.Contracts.GetExportedContracts())
                        yield return CSharpSyntaxTree.ParseText(SourceText.From(text), options, path: GetReferencedPath(assembly.Name));

                    continue;
                }

                // Only the assemblies that know the attribute can use it: the other ones are not decoded.
                if (assembly.Name != PreludeNamespace && !assembly.Modules.Any(m => m.ReferencedAssemblies.Any(a => a.Name == PreludeNamespace)))
                    continue;

                foreach (var attribute in assembly.GetAttributes())
                {
                    if (IsPreludeType(attribute.AttributeClass, "ContractSourceAttribute") && attribute.CommonConstructorArguments is [{ ValueInternal: string text }])
                        yield return CSharpSyntaxTree.ParseText(SourceText.From(text), options, path: GetReferencedPath(assembly.Name));
                }
            }
        }

        private readonly ConcurrentDictionary<SyntaxNode, InContainerBinder> _referencedScopes = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The trees of the references do not belong to the compilation. Their names are resolved like the ones of a source, from the
        /// namespaces and the <c>using</c> directives around them, and from the prelude.
        /// </summary>
        private InContainerBinder GetReferencedScope(SyntaxNode container)
            => _referencedScopes.GetOrAdd(container, container =>
            {
                if (container is CompilationUnitSyntax unit)
                {
                    var global = new InContainerBinder(_compilation.GlobalNamespace, new BuckStopsHereBinder(_compilation, associatedFileIdentifier: null));
                    return new InContainerBinder(_compilation.GlobalNamespace, AddUsings(unit.Usings, global, [GetType(PreludeNamespace + ".ContractFunctions"), GetType(PreludeNamespace + ".ContractFunctions").ContainingNamespace]));
                }

                var declaration = (BaseNamespaceDeclarationSyntax)container;
                var result = GetReferencedScope(declaration.Parent!);
                var names = declaration.Name.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().ToImmutableArray();
                for (int i = 0; i < names.Length; i++)
                {
                    var parent = (NamespaceSymbol)result.Container;
                    var name = names[i].Identifier.ValueText;
                    var symbol = parent.GetNestedNamespace(name) ?? new MissingNamespaceSymbol(parent, name);
                    result = new InContainerBinder(symbol, i == names.Length - 1 ? AddUsings(declaration.Usings, result, []) : result);
                }

                return result;
            });

        private Binder AddUsings(SyntaxList<UsingDirectiveSyntax> directives, Binder next, ImmutableArray<NamespaceOrTypeSymbol> prelude)
        {
            var symbols = directives.Select(u => (u.Alias, Symbol: next.BindNamespaceOrTypeSymbol(u.NamespaceOrType, BindingDiagnosticBag.Discarded).NamespaceOrTypeSymbol)).ToImmutableArray();
            var usings = WithUsingNamespacesAndTypesBinder.Create(
                symbols.Where(u => u.Alias is null).Select(u => u.Symbol).Concat(prelude).Where(s => s is object and not ErrorTypeSymbol).Distinct()
                    .Select(s => new NamespaceOrTypeAndUsingDirective(s!, usingDirective: null, dependencies: default)).ToImmutableArray(),
                next);

            var aliases = ImmutableDictionary.CreateBuilder<string, AliasAndUsingDirective>();
            foreach (var (alias, symbol) in symbols)
            {
                if (alias is object && symbol is object)
                    aliases[alias.Name.Identifier.ValueText] = new AliasAndUsingDirective(AliasSymbol.CreateCustomDebugInfoAlias(symbol, alias.Name.Identifier, _compilation.GlobalNamespace, isExtern: false), usingDirective: null);
            }

            return WithExternAndUsingAliasesBinder.Create([], aliases.ToImmutable(), usings);
        }
    }
}
