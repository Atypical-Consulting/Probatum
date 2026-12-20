// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp.FormalVerification;
using Microsoft.CodeAnalysis.PooledObjects;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp
{
    public sealed partial class CSharpCompilation
    {
        private ContractManager? _lazyContracts;

        /// <summary>The contracts of this compilation and of its references.</summary>
        internal ContractManager Contracts
            => _lazyContracts ?? System.Threading.Interlocked.CompareExchange(ref _lazyContracts, new ContractManager(this), null) ?? _lazyContracts;
    }
}

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>
    /// Finds, binds and caches the contracts. The modifiers of the specification language are read from the syntax: the
    /// symbols do not know them, so that they behave exactly like the ones of the standard compiler.
    /// </summary>
    internal sealed partial class ContractManager
    {
        internal const string PreludeNamespace = "Probatum.Contracts";

        private readonly CSharpCompilation _compilation;
        private readonly ConcurrentDictionary<MethodSymbol, MemberContract> _contracts = new(ReferenceEqualityComparer.Instance);
        private readonly ConcurrentDictionary<MethodSymbol, BoundBlock?> _pureBodies = new(ReferenceEqualityComparer.Instance);
        private readonly ConcurrentDictionary<MethodSymbol, (bool UsesGhostState, ImmutableArray<MethodSymbol> Callees)> _ghostUses = new(ReferenceEqualityComparer.Instance);

        internal ContractManager(CSharpCompilation compilation)
        {
            _compilation = compilation;
            IsEnabled = compilation.SyntaxTrees is [var tree, ..] && ((CSharpParseOptions)tree.Options).IsFeatureEnabled(MessageID.IDS_FeatureContracts);
            IsVerificationEnabled = IsEnabled && compilation.Feature("verifyContracts") is not (null or "false");
            _outOfBand = new Lazy<OutOfBandContracts>(() => new OutOfBandContracts(this));
            _subsetTypes = new Lazy<ImmutableDictionary<string, ImmutableArray<SubsetType>>>(BindSubsetTypes);
            _integerType = new Lazy<NamedTypeSymbol>(() => GetType("System.Numerics.BigInteger"));
            _sequenceType = new Lazy<NamedTypeSymbol>(() => GetType(PreludeNamespace + ".seq`1"));
        }

        /// <summary>The syntax of the contracts is available.</summary>
        internal bool IsEnabled { get; }

        /// <summary>The compilation proves its contracts (<c>VerifyContracts</c>).</summary>
        internal bool IsVerificationEnabled { get; }

        #region Types

        private readonly Lazy<NamedTypeSymbol> _integerType;
        private readonly Lazy<NamedTypeSymbol> _sequenceType;

        /// <summary><c>integer</c>, the unbounded integers.</summary>
        internal NamedTypeSymbol IntegerType => _integerType.Value;

        internal NamedTypeSymbol GetSequenceType(TypeWithAnnotations elementType) => _sequenceType.Value is ErrorTypeSymbol error ? error : _sequenceType.Value.Construct([elementType]);

        private NamedTypeSymbol GetType(string metadataName)
            => _compilation.GetTypeByMetadataName(metadataName)
                ?? new ExtendedErrorTypeSymbol(_compilation, metadataName, arity: 0, new CSDiagnosticInfo(ErrorCode.ERR_PredefinedTypeNotFound, metadataName));

        internal static bool IsPreludeType(TypeSymbol? type, string name)
            => type is NamedTypeSymbol named && named.Name == name && IsInPrelude(named);

        internal static bool IsInPrelude(NamedTypeSymbol type)
            => type.ContainingType is null
                && type.ContainingNamespace is { Name: "Contracts", ContainingNamespace: { Name: "Probatum", ContainingNamespace.IsGlobalNamespace: true } };

        internal static GhostCollectionKind GetGhostCollection(TypeSymbol? type)
            => type is NamedTypeSymbol { TypeKind: TypeKind.Struct, Arity: 1 or 2 } named && IsInPrelude(named)
                ? (named.Name, named.Arity) switch
                {
                    ("seq", 1) => GhostCollectionKind.Sequence,
                    ("set", 1) => GhostCollectionKind.Set,
                    ("multiset", 1) => GhostCollectionKind.Multiset,
                    ("map", 2) => GhostCollectionKind.Map,
                    _ => GhostCollectionKind.None,
                }
                : GhostCollectionKind.None;

        /// <summary>The type of <c>x</c> in <c>x in S</c>, or default when <paramref name="type"/> is not a mathematical collection.</summary>
        internal static TypeWithAnnotations GetGhostElementType(TypeSymbol? type)
            => GetGhostCollection(type) == GhostCollectionKind.None ? default : ((NamedTypeSymbol)type!).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics[0];

        #endregion

        #region Modifiers

        internal ContractModifiers GetModifiers(Symbol symbol)
        {
            if (!IsEnabled)
                return ContractModifiers.None;

            symbol = symbol.OriginalDefinition;
            switch (symbol)
            {
                case ContractLocalSymbol or ContractGhostFieldSymbol:
                    return ContractModifiers.Ghost;

                case LocalSymbol { HasSourceLocation: true } local:
                    return local.GetDeclaratorSyntax() is VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax declaration }
                        ? GetModifiers(declaration.Modifiers)
                        : ContractModifiers.None;

                case ParameterSymbol parameter when parameter.ContainingSymbol is MethodSymbol method && _outOfBand.Value.TryGetMember(method.OriginalDefinition, out var member):
                    return member.PureParameters.Contains(parameter.Ordinal) ? ContractModifiers.Pure : ContractModifiers.None;

                case MethodSymbol method when _outOfBand.Value.TryGetMember(method, out var member):
                    return member.Modifiers;
            }

            var result = ContractModifiers.None;
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                var syntax = reference.GetSyntax();
                result |= syntax switch
                {
                    VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field } => GetModifiers(field.Modifiers),
                    AccessorDeclarationSyntax { Parent.Parent: MemberDeclarationSyntax property } accessor => GetModifiers(accessor.Modifiers) | GetModifiers(property.Modifiers),
                    ArrowExpressionClauseSyntax { Parent: MemberDeclarationSyntax property } => GetModifiers(property.Modifiers),
                    MemberDeclarationSyntax member => GetModifiers(member.Modifiers),
                    BaseParameterSyntax parameter => GetModifiers(parameter.Modifiers),
                    _ => ContractModifiers.None,
                };
            }

            return result;
        }

        private static ContractModifiers GetModifiers(SyntaxTokenList tokens)
        {
            var result = ContractModifiers.None;
            foreach (var token in tokens)
                result |= GetModifier(token.Kind());

            return result;
        }

        internal static ContractModifiers GetModifier(SyntaxKind kind) => kind switch
        {
            SyntaxKind.PureKeyword => ContractModifiers.Pure,
            SyntaxKind.GhostKeyword => ContractModifiers.Ghost,
            SyntaxKind.LemmaKeyword => ContractModifiers.Lemma,
            SyntaxKind.OpaqueKeyword => ContractModifiers.Opaque,
            SyntaxKind.OwnedKeyword => ContractModifiers.Owned,
            _ => ContractModifiers.None,
        };

        private ImmutableHashSet<string>? _lazyGhostMethodNames;

        /// <summary>A method with this name is declared <c>ghost</c> or <c>lemma</c>.</summary>
        internal bool IsGhostMethodName(string? name)
        {
            _lazyGhostMethodNames ??= _compilation.SyntaxTrees
                .SelectMany(t => t.GetRoot().DescendantNodes(n => n is not (StatementSyntax or ExpressionSyntax)).OfType<MethodDeclarationSyntax>())
                .Where(m => (GetModifiers(m.Modifiers) & (ContractModifiers.Ghost | ContractModifiers.Lemma)) != 0)
                .Select(m => m.Identifier.ValueText)
                .Concat(_outOfBand.Value.GhostMethodNames)
                .ToImmutableHashSet();

            return name is object && _lazyGhostMethodNames.Contains(name);
        }

        internal bool IsPure(Symbol symbol) => (GetModifiers(symbol) & ContractModifiers.Pure) != 0;

        /// <summary>The declaration says that the symbol is ghost: <c>ghost</c>, <c>lemma</c>, or a variable of a contract.</summary>
        internal bool IsDeclaredGhost(Symbol symbol) => (GetModifiers(symbol) & (ContractModifiers.Ghost | ContractModifiers.Lemma)) != 0;

        /// <summary>
        /// The symbol does not exist in the compiled code: it is declared ghost, or it is a pure member whose body uses ghost state.
        /// </summary>
        internal bool IsGhost(Symbol symbol)
        {
            if (!IsEnabled)
                return false;

            if (IsDeclaredGhost(symbol))
                return true;

            if (symbol is PropertySymbol { GetMethod: { } getter })
                symbol = getter;

            if (symbol is not MethodSymbol method || !IsPure(method))
                return false;

            // The property is transitive, and pure functions may be mutually recursive.
            var visited = new HashSet<MethodSymbol>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<MethodSymbol>();
            pending.Push(method.OriginalDefinition);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (!visited.Add(current))
                    continue;

                if (IsDeclaredGhost(current))
                    return true;

                var (usesGhostState, callees) = _ghostUses.GetOrAdd(current, FindGhostUses);
                if (usesGhostState)
                    return true;

                foreach (var callee in callees)
                    pending.Push(callee);
            }

            return false;
        }

        private (bool, ImmutableArray<MethodSymbol>) FindGhostUses(MethodSymbol method)
        {
            if (GetPureBody(method) is not { } body)
                return (false, []);

            var walker = new GhostUseWalker(this);
            walker.Visit(body);
            return (walker.UsesGhostState, walker.PureCallees.ToImmutableArray());
        }

        #endregion

        /// <summary>The member is declared here, and it must be proven.</summary>
        internal bool IsVerified(MethodSymbol method)
            => IsVerificationEnabled && method.OriginalDefinition.DeclaringCompilation == _compilation && !IsExcluded(method);

        /// <summary>The member, its property or one of its types is marked <c>[NotVerified]</c>.</summary>
        private static bool IsExcluded(Symbol symbol)
        {
            for (Symbol? current = symbol.OriginalDefinition; current is not (null or NamespaceSymbol); current = current.ContainingSymbol)
            {
                if (hasAttribute(current) || current is MethodSymbol { AssociatedSymbol: { } property } && hasAttribute(property))
                    return true;
            }

            return false;

            static bool hasAttribute(Symbol symbol) => symbol.GetAttributes().Any(a => IsPreludeType(a.AttributeClass, "NotVerifiedAttribute"));
        }

        /// <summary>How many times the verifier may unfold the body of a function.</summary>
        internal int GetFuel(MethodSymbol method)
        {
            const int DefaultFuel = 2;
            if ((GetModifiers(method) & ContractModifiers.Opaque) != 0)
                return 0;

            Symbol symbol = method.OriginalDefinition;
            var attribute = symbol.GetAttributes().Concat((symbol as MethodSymbol)?.AssociatedSymbol?.GetAttributes() ?? [])
                .FirstOrDefault(a => IsPreludeType(a.AttributeClass, "FuelAttribute"));

            return attribute?.CommonConstructorArguments is [{ ValueInternal: int depth }] ? Math.Max(depth, 0) : DefaultFuel;
        }

        /// <summary>The body of a pure function, for the callers that unfold it, or null when there is none.</summary>
        internal BoundBlock? GetPureBody(MethodSymbol method)
            => _pureBodies.GetOrAdd(method.OriginalDefinition, m => BindBody(m) switch
            {
                BoundNonConstructorMethodBody body => body.BlockBody ?? body.ExpressionBody,
                BoundBlock block => block,
                _ => null,
            });

        /// <summary>The body of a member of the source, or null. The errors are reported when the member itself is compiled.</summary>
        private static BoundNode? BindBody(MethodSymbol method)
            => method is SourceMemberMethodSymbol { IsAbstract: false, IsExtern: false, IsImplicitlyDeclared: false } source && source.TryGetBodyBinder() is { } binder
                ? binder.BindMethodBody(source.SyntaxNode, BindingDiagnosticBag.Discarded)
                : null;

        #region Contracts

        internal MemberContract GetContract(MethodSymbol method)
        {
            method = method.OriginalDefinition;
            return _contracts.GetOrAdd(method.PartialDefinitionPart ?? method, BindContract);
        }

        private MemberContract BindContract(MethodSymbol method)
        {
            var diagnostics = BindingDiagnosticBag.GetInstance(withDiagnostics: true, withDependencies: false);
            var requires = ArrayBuilder<Precondition>.GetInstance();
            var ensures = ArrayBuilder<BoundExpression>.GetInstance();
            var throws = ArrayBuilder<ExceptionalPostcondition>.GetInstance();
            var modifies = ArrayBuilder<BoundExpression>.GetInstance();
            var reads = ArrayBuilder<BoundExpression>.GetInstance();
            var decreases = ArrayBuilder<BoundExpression>.GetInstance();
            Location? decreasesStar = null;

            var syntax = method.GetNonNullSyntaxNode();
            var resultType = method.ReturnsVoid || method.MethodKind == MethodKind.Constructor
                ? TypeWithAnnotations.Create(new ExtendedErrorTypeSymbol(_compilation, "result", arity: 0, errorInfo: null))
                : method.ReturnTypeWithAnnotations;
            var result = new ContractLocalSymbol(ContractLocalKind.Result, method, "result", resultType, syntax);

            bool isOutOfBand = _outOfBand.Value.TryGetMember(method, out var outOfBand);
            foreach (var (clauses, scope) in isOutOfBand ? outOfBand!.Clauses : GetClauses(method))
            {
                if (clauses.Count == 0)
                    continue;

                var memberBinder = scope(clauses[0]);
                var stateBinder = new ContractBinder(memberBinder, ContractContext.Ghost);
                var exitBinder = new ContractBinder(memberBinder, ContractContext.Ghost | ContractContext.Old);
                var ensuresBinder = new ContractBinder(exitBinder, locals: [result]);

                foreach (var clause in clauses)
                {
                    switch (clause)
                    {
                        case RequiresClauseSyntax r:
                            requires.Add(new Precondition(
                                bindCondition(stateBinder, r.Condition),
                                r.Otherwise is { } otherwise && !otherwise.Type.IsMissing ? bindException(stateBinder, otherwise.Type) : null));
                            break;

                        case EnsuresClauseSyntax e:
                            ensures.Add(bindCondition(ensuresBinder, e.Condition));
                            break;

                        case ThrowsClauseSyntax t:
                            throws.Add(new ExceptionalPostcondition(
                                bindException(stateBinder, t.Type),
                                t.Ensures ?? (SyntaxNode)t,
                                t.Ensures is null ? null : bindCondition(exitBinder, t.Ensures.Condition)));
                            break;

                        case FrameClauseSyntax frame:
                            var target = frame.IsKind(SyntaxKind.ModifiesClause) ? modifies : reads;
                            foreach (var expression in frame.Expressions)
                                target.Add(check(stateBinder.BindFrame(expression, diagnostics), isCondition: false));
                            break;

                        case DecreasesClauseSyntax { AsteriskToken.RawKind: not 0 } star:
                            decreasesStar = star.Location;
                            if (IsPure(method))
                                diagnostics.Add(VerificationDiagnostic.DecreasesStarNotAllowed, star.Location);
                            break;

                        case DecreasesClauseSyntax measure:
                            foreach (var expression in measure.Expressions)
                                decreases.Add(check(stateBinder.BindSpecificationValue(expression, diagnostics), isCondition: false));
                            break;
                    }
                }
            }

            var isSpecified = isOutOfBand || requires.Count + ensures.Count + throws.Count + modifies.Count + reads.Count + decreases.Count > 0
                || decreasesStar is object || GetModifiers(method) != ContractModifiers.None || IsVerified(method);

            return new MemberContract
            {
                Method = method,
                Requires = requires.ToImmutableAndFree(),
                Ensures = ensures.ToImmutableAndFree(),
                Throws = throws.ToImmutableAndFree(),
                Modifies = modifies.ToImmutableAndFree(),
                Reads = reads.ToImmutableAndFree(),
                Decreases = decreases.ToImmutableAndFree(),
                DecreasesStar = decreasesStar,
                Result = result,
                IsSpecified = isSpecified,
                Diagnostics = diagnostics.ToReadOnlyAndFree().Diagnostics,
            };

            BoundExpression bindCondition(Binder binder, ExpressionSyntax condition)
                => check(binder.BindSpecification(condition, diagnostics), isCondition: true);

            BoundExpression check(BoundExpression expression, bool isCondition)
            {
                SpecificationChecker.Check(this, expression, method, checkVisibility: isCondition && !isOutOfBand, diagnostics);
                return expression;
            }

            TypeSymbol bindException(Binder binder, TypeSyntax syntax)
            {
                var type = binder.BindType(syntax, diagnostics).Type;
                var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
                if (!type.IsErrorType() && !_compilation.IsExceptionType(type, ref useSiteInfo))
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, syntax.Location, "an exception type is expected");

                return type;
            }
        }

        /// <summary>The clauses of a source member, with the scope that they are bound in.</summary>
        private IEnumerable<(SyntaxList<ContractClauseSyntax> Clauses, Func<SyntaxNode, Binder> Scope)> GetClauses(MethodSymbol method)
        {
            foreach (var reference in method.DeclaringSyntaxReferences)
            {
                switch (reference.GetSyntax())
                {
                    case MethodDeclarationSyntax declaration:
                        yield return (declaration.ContractClauses, getScope);
                        break;

                    case ConstructorDeclarationSyntax declaration:
                        yield return (declaration.ContractClauses, getScope);
                        break;

                    case AccessorDeclarationSyntax { Parent.Parent: var property } accessor:
                        if (method.MethodKind == MethodKind.PropertyGet)
                            yield return (getPropertyClauses(property), getScope);

                        yield return (accessor.ContractClauses, getScope);
                        break;

                    case ArrowExpressionClauseSyntax { Parent: var property }:
                        yield return (getPropertyClauses(property), getScope);
                        break;
                }
            }

            Binder getScope(SyntaxNode clause)
                => new InMethodBinder(method, _compilation.GetBinderFactory(clause.SyntaxTree).GetBinder(clause));

            static SyntaxList<ContractClauseSyntax> getPropertyClauses(SyntaxNode? property) => property switch
            {
                PropertyDeclarationSyntax p => p.ContractClauses,
                IndexerDeclarationSyntax i => i.ContractClauses,
                _ => default,
            };
        }

        #endregion

        #region Subset types

        private readonly Lazy<ImmutableDictionary<string, ImmutableArray<SubsetType>>> _subsetTypes;

        /// <summary>The type syntaxes that name a subset type. The symbols only know the base type.</summary>
        private readonly ConcurrentDictionary<SyntaxNode, string> _subsetTypeUses = new(ReferenceEqualityComparer.Instance);

        internal IEnumerable<SubsetType> SubsetTypes => _subsetTypes.Value.Values.SelectMany(t => t);

        /// <summary>
        /// Resolves a name that is not the one of an ordinary type: <c>integer</c>, or a subset type, which stands for its base type.
        /// </summary>
        internal TypeWithAnnotations LookupType(IdentifierNameSyntax node, Binder binder)
        {
            var name = node.Identifier.ValueText;
            if (name == "integer")
                return TypeWithAnnotations.Create(IntegerType);

            foreach (var declaration in _subsetTypeDeclarations.Value)
            {
                if (declaration.Syntax.Identifier.ValueText == name && isVisible(declaration.Namespace))
                {
                    _subsetTypeUses.TryAdd(node, declaration.Namespace + "." + name);
                    return declaration.BaseType.Value;
                }
            }

            return default;

            bool isVisible(string container)
            {
                for (var current = binder; current is object; current = current.Next)
                {
                    if (current is InContainerBinder { Container: NamespaceSymbol scope } && GetFullName(scope) == container
                        || current is WithUsingNamespacesAndTypesBinder imports && imports.GetUsings(basesBeingResolved: null).Any(u => u.NamespaceOrType is NamespaceSymbol n && GetFullName(n) == container))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>The subset type that a type syntax names, or null.</summary>
        internal SubsetType? GetSubsetType(SyntaxNode? type)
            => type is object && _subsetTypeUses.TryGetValue(type is QualifiedNameSyntax qualified ? qualified.Right : type, out var name)
                ? _subsetTypes.Value[name][0]
                : null;

        /// <summary>The subset type that the declaration of a symbol gives to it, or null.</summary>
        internal SubsetType? GetSubsetType(Symbol symbol) => GetSubsetType(GetTypeSyntax(symbol));

        /// <summary>The type syntax in the declaration of a variable, a member or a method (its return type).</summary>
        internal static TypeSyntax? GetTypeSyntax(Symbol symbol)
        {
            symbol = symbol.OriginalDefinition;
            var syntax = symbol is LocalSymbol { HasSourceLocation: true } local ? local.GetDeclaratorSyntax()
                : symbol.DeclaringSyntaxReferences is [var reference, ..] ? reference.GetSyntax()
                : null;

            return syntax switch
            {
                VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } => declaration.Type,
                ParameterSyntax parameter => parameter.Type,
                MethodDeclarationSyntax method => method.ReturnType,
                LocalFunctionStatementSyntax function => function.ReturnType,
                PropertyDeclarationSyntax property => property.Type,
                IndexerDeclarationSyntax indexer => indexer.Type,
                AccessorDeclarationSyntax { Parent.Parent: BasePropertyDeclarationSyntax property } => property.Type,
                ArrowExpressionClauseSyntax { Parent: BasePropertyDeclarationSyntax property } => property.Type,
                QuantifierVariableSyntax variable => variable.Type,
                _ => null,
            };
        }

        /// <summary>The namespace members that only exist in the specification language, with the namespace that contains them.</summary>
        private static IEnumerable<T> GetDeclarations<T>(SyntaxNode root) where T : MemberDeclarationSyntax
            => root.ChildNodes().SelectMany(n => n is T declaration ? [declaration] : n is BaseNamespaceDeclarationSyntax ? GetDeclarations<T>(n) : []);

        private static string GetFullName(NamespaceSymbol symbol)
            => symbol.IsGlobalNamespace ? "" : symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

        private Lazy<ImmutableArray<(SubsetTypeDeclarationSyntax Syntax, string Namespace, Lazy<TypeWithAnnotations> BaseType)>> _subsetTypeDeclarations
            => field ??= new(() => _compilation.SyntaxTrees
                .SelectMany(t => GetDeclarations<SubsetTypeDeclarationSyntax>(t.GetRoot()))
                .Select(d => (d, GetNamespace(d), new Lazy<TypeWithAnnotations>(() => GetScope(d).BindType(d.BaseType, BindingDiagnosticBag.Discarded))))
                .ToImmutableArray());

        private Binder GetScope(MemberDeclarationSyntax declaration)
            => _compilation.GetBinderFactory(declaration.SyntaxTree).GetBinder(declaration);

        private string GetNamespace(MemberDeclarationSyntax declaration)
        {
            for (Binder? current = GetScope(declaration); current is object; current = current.Next)
            {
                if (current is InContainerBinder { Container: NamespaceSymbol scope })
                    return GetFullName(scope);
            }

            return "";
        }

        private ImmutableDictionary<string, ImmutableArray<SubsetType>> BindSubsetTypes()
            => _subsetTypeDeclarations.Value
                .GroupBy(d => d.Namespace + "." + d.Syntax.Identifier.ValueText)
                .ToImmutableDictionary(g => g.Key, g => g.Select((d, index) => BindSubsetType(d.Syntax, d.Namespace, isDuplicate: index > 0)).ToImmutableArray());

        private SubsetType BindSubsetType(SubsetTypeDeclarationSyntax syntax, string @namespace, bool isDuplicate)
        {
            var diagnostics = BindingDiagnosticBag.GetInstance(withDiagnostics: true, withDependencies: false);
            if (isDuplicate)
                diagnostics.Add(ErrorCode.ERR_DuplicateNameInNS, syntax.Identifier.GetLocation(), syntax.Identifier.ValueText, @namespace);

            var scope = GetScope(syntax);
            var baseType = scope.BindType(syntax.BaseType, diagnostics);
            var value = new ContractLocalSymbol(ContractLocalKind.SubsetValue, _compilation.SourceModule.GlobalNamespace, syntax.ValueIdentifier.ValueText, baseType, syntax, syntax.ValueIdentifier);
            var condition = new ContractBinder(scope, ContractContext.Ghost, [value]).BindSpecification(syntax.Condition, diagnostics);
            SpecificationChecker.Check(this, condition, owner: null, checkVisibility: false, diagnostics);
            return new SubsetType(syntax.Identifier.ValueText, @namespace, syntax, baseType, value, condition, diagnostics.ToReadOnlyAndFree().Diagnostics);
        }

        #endregion
    }
}
