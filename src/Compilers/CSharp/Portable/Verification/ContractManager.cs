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
        private readonly ConcurrentDictionary<Symbol, bool> _ghosts = new(ReferenceEqualityComparer.Instance);
        private readonly ConcurrentDictionary<MethodSymbol, (bool UsesGhostState, ImmutableArray<MethodSymbol> Callees)> _ghostUses = new(ReferenceEqualityComparer.Instance);

        internal ContractManager(CSharpCompilation compilation)
        {
            _compilation = compilation;
            IsEnabled = compilation.SyntaxTrees is [var tree, ..] && ((CSharpParseOptions)tree.Options).IsFeatureEnabled(MessageID.IDS_FeatureContracts);
            IsVerificationEnabled = IsEnabled && compilation.Feature("verifyContracts") is not (null or "false");
            _outOfBand = new Lazy<OutOfBandContracts>(() => new OutOfBandContracts(this));
            _referencedContracts = new Lazy<ImmutableArray<SyntaxTree>>(() => GetReferencedContracts().ToImmutableArray());
            _subsetTypes = new Lazy<ImmutableDictionary<SyntaxNode, SubsetType>>(BindSubsetTypes);
            _integerType = new Lazy<NamedTypeSymbol>(() => GetType("System.Numerics.BigInteger"));
            _sequenceType = new Lazy<NamedTypeSymbol>(() => GetType(PreludeNamespace + ".seq`1"));
        }

        /// <summary>The syntax of the contracts is available.</summary>
        internal bool IsEnabled { get; }

        internal SemanticModel GetSemanticModel(SyntaxTree tree) => _compilation.GetSemanticModel(tree);

        internal Conversions Conversions => _compilation.Conversions;

        internal bool IsSource(SyntaxNode syntax) => _compilation.ContainsSyntaxTree(syntax.SyntaxTree);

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

        /// <summary>
        /// A method that returns a <c>Task</c> or a <c>ValueTask</c>: its contract describes the value that "await" gives, and the
        /// state in which the task ends. The value of a pure method is the task itself.
        /// </summary>
        internal bool IsTaskMethod(MethodSymbol method)
        {
            method = method.OriginalDefinition;
            return method.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation && IsTask(method.ReturnType) && !IsPure(method);
        }

        /// <summary>
        /// A method whose body yields the elements of an <c>IEnumerable&lt;T&gt;</c>: its contract describes the sequence of all these
        /// elements, and the state in which the iteration ends.
        /// </summary>
        internal bool IsIteratorMethod(MethodSymbol method)
        {
            method = method.OriginalDefinition;
            return IsEnabled && method.ReturnType.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
                && (method.IsIterator || _outOfBand.Value.TryGetMember(method, out var member) && member.IsIterator);
        }

        internal bool IsTask(TypeSymbol? type)
        {
            return isWellKnown(WellKnownType.System_Threading_Tasks_Task) || isWellKnown(WellKnownType.System_Threading_Tasks_Task_T)
                || isWellKnown(WellKnownType.System_Threading_Tasks_ValueTask) || isWellKnown(WellKnownType.System_Threading_Tasks_ValueTask_T);

            bool isWellKnown(WellKnownType wellKnown) => type is not null && _compilation.GetWellKnownType(wellKnown).Equals(type.OriginalDefinition, TypeCompareKind.AllIgnoreOptions);
        }

        /// <summary>The type of <c>result</c> in the contract of the method, or default when there is no result.</summary>
        internal TypeWithAnnotations GetResultType(MethodSymbol method)
            => method.ReturnsVoid || method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor ? default
                : IsIteratorMethod(method) ? TypeWithAnnotations.Create(GetSequenceType(GetElementType(method)))
                : !IsTaskMethod(method) ? GetReturnedType(method)
                : ((NamedTypeSymbol)method.ReturnType).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics is [var value] ? value : default;

        /// <summary>
        /// The type of the value that the method returns: <c>[return: MaybeNull]</c> admits null, and a result that a member replaced by
        /// this one excludes null excludes it here too, whatever the annotation of this method says: its callers assume it.
        /// </summary>
        private static TypeWithAnnotations GetReturnedType(MethodSymbol method)
        {
            var type = method.ReturnTypeWithAnnotations;
            return IsResultMaybeNull(method) ? AdmitNull(type)
                : type.NullableAnnotation.IsAnnotated() && GetBaseMethods(method).Any(ExcludesNullResult) ? ExcludeNull(type)
                : type;
        }

        /// <summary>The result of the method excludes null, by its own type or by the one of a member that it replaces.</summary>
        private static bool ExcludesNullResult(MethodSymbol method)
            => !IsResultMaybeNull(method) && (Logic.IsNonNullable(method.ReturnTypeWithAnnotations) || GetBaseMethods(method).Any(ExcludesNullResult));

        #region Nullable flow attributes

        /// <summary>
        /// <c>[return: MaybeNull]</c>: the result may be null although its type excludes null. An override or an implementation only
        /// returns null where every member that it replaces allows it, since their callers assume what they say.
        /// </summary>
        internal static bool IsResultMaybeNull(MethodSymbol method)
            => (method.ReturnTypeFlowAnalysisAnnotations & FlowAnalysisAnnotations.MaybeNull) == FlowAnalysisAnnotations.MaybeNull
                && GetBaseMethods(method).All(IsResultMaybeNull);

        /// <summary>
        /// The nullable flow attributes of a parameter that the verifier reads: <c>[AllowNull]</c> on a parameter that receives a value,
        /// <c>[MaybeNull]</c> and <c>[MaybeNullWhen(b)]</c> on a <c>ref</c> or <c>out</c> parameter. A member that overrides or implements
        /// another one receives null when either of them allows it, and gives back null only where both allow it. A type that admits null
        /// in the member replaced counts as these attributes, since C# only warns when the annotations differ.
        /// </summary>
        internal static FlowAnalysisAnnotations GetNullFlow(ParameterSymbol parameter)
        {
            if (parameter.ContainingSymbol is not MethodSymbol method)
                return FlowAnalysisAnnotations.None;

            var own = parameter.FlowAnalysisAnnotations;
            var result = (parameter.RefKind == RefKind.Out ? FlowAnalysisAnnotations.None : own & FlowAnalysisAnnotations.AllowNull)
                | (parameter.RefKind is RefKind.Ref or RefKind.Out ? own & FlowAnalysisAnnotations.MaybeNull : FlowAnalysisAnnotations.None);

            // [MaybeNullWhen(b)] speaks of a result of type bool, and means nothing for another member.
            if ((result & FlowAnalysisAnnotations.MaybeNull) != FlowAnalysisAnnotations.MaybeNull && method.ReturnType.SpecialType != SpecialType.System_Boolean)
                result &= ~FlowAnalysisAnnotations.MaybeNull;

            foreach (var parent in GetBaseMethods(method))
            {
                if (parent.Parameters.Length != method.Parameters.Length)
                    continue;

                var parentParameter = parent.Parameters[parameter.Ordinal];
                var inherited = GetNullFlow(parentParameter);

                // A parameter whose type admits null in a member that this one replaces receives null, and may give it back there.
                if (Logic.IsNonNullable(parameter.TypeWithAnnotations) && !Logic.IsNonNullable(parentParameter.TypeWithAnnotations))
                {
                    inherited |= (parameter.RefKind == RefKind.Out ? FlowAnalysisAnnotations.None : FlowAnalysisAnnotations.AllowNull)
                        | (parameter.RefKind is RefKind.Ref or RefKind.Out ? FlowAnalysisAnnotations.MaybeNull : FlowAnalysisAnnotations.None);
                }

                result = ((result | inherited) & FlowAnalysisAnnotations.AllowNull) | (result & inherited & FlowAnalysisAnnotations.MaybeNull);
            }

            return result;
        }

        /// <summary>The type of what a parameter receives: <c>[AllowNull]</c>, or a type that admits null in a member replaced, admits null.</summary>
        internal static TypeWithAnnotations GetInputType(ParameterSymbol parameter)
            => (GetNullFlow(parameter) & FlowAnalysisAnnotations.AllowNull) != 0 ? AdmitNull(parameter.TypeWithAnnotations) : parameter.TypeWithAnnotations;

        /// <summary>
        /// The type of what a <c>ref</c> or <c>out</c> parameter gives back: <c>[MaybeNull]</c> admits null, and <c>[MaybeNullWhen(b)]</c>
        /// on the result <c>b</c> only, which the caller learns separately.
        /// </summary>
        internal static TypeWithAnnotations GetOutputType(ParameterSymbol parameter)
            => (GetNullFlow(parameter) & FlowAnalysisAnnotations.MaybeNull) != 0 ? AdmitNull(parameter.TypeWithAnnotations) : parameter.TypeWithAnnotations;

        /// <summary>
        /// The type of the parameter in the body, which admits null when it receives or may give back null. The value that a
        /// <c>ref</c> or <c>out</c> parameter gives back is then checked when the member returns.
        /// </summary>
        internal static TypeWithAnnotations GetVariableType(ParameterSymbol parameter)
            => GetNullFlow(parameter) != FlowAnalysisAnnotations.None ? AdmitNull(parameter.TypeWithAnnotations) : parameter.TypeWithAnnotations;

        private static TypeWithAnnotations AdmitNull(TypeWithAnnotations type)
            => TypeWithAnnotations.Create(type.Type, NullableAnnotation.Annotated, type.CustomModifiers);

        private static TypeWithAnnotations ExcludeNull(TypeWithAnnotations type)
            => TypeWithAnnotations.Create(type.Type, NullableAnnotation.NotAnnotated, type.CustomModifiers);

        #endregion

        /// <summary>The type of the elements that an iterator yields.</summary>
        internal static TypeWithAnnotations GetElementType(MethodSymbol iterator) => ((NamedTypeSymbol)iterator.ReturnType).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics[0];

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
            if (symbol is FieldSymbol { AssociatedSymbol: PropertySymbol automatic })
                symbol = automatic;

            // No name designates it, and the search for the declarations of 'contracts for' can need to know what its statements are.
            if ((symbol as MethodSymbol ?? symbol.ContainingSymbol) is SynthesizedSimpleProgramEntryPointSymbol or LocalFunctionSymbol or LambdaSymbol && symbol is not LocalSymbol)
                return ContractModifiers.None;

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

                case FieldSymbol or PropertySymbol when _outOfBand.Value.Modifiers.TryGetValue(symbol, out var modifiers):
                    return modifiers;
            }

            // Another project of the same solution says the same things as its compiled assembly.
            if (symbol.DeclaringCompilation != _compilation)
                return ContractModifiers.None;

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

        /// <summary>The member does not exist in the assembly that its compilation produces.</summary>
        internal static bool IsErased(Symbol symbol)
            => symbol.DeclaringCompilation is { Contracts: { IsEnabled: true } contracts } && contracts.IsGhost((symbol as FieldSymbol)?.AssociatedSymbol ?? (symbol as MethodSymbol)?.AssociatedSymbol ?? symbol);

        /// <summary>
        /// The symbol does not exist in the compiled code: it is declared ghost, or it is a pure member whose body uses ghost state.
        /// </summary>
        internal bool IsGhost(Symbol symbol)
        {
            return IsEnabled && _ghosts.GetOrAdd(symbol.OriginalDefinition, isGhost);

            bool isGhost(Symbol symbol)
            {
                if (IsDeclaredGhost(symbol))
                    return true;

                if (symbol is PropertySymbol { GetMethod: { } getter })
                    symbol = getter;

                if (symbol is not MethodSymbol method)
                    return false;

                // An override exists when the member that it overrides does.
                if (GetBaseMethods(method) is { IsEmpty: false } parents)
                    return parents.Any(p => IsGhost(p));

                if (!IsPure(method))
                    return false;

                // The property is transitive, and pure functions may be mutually recursive.
                var visited = new HashSet<MethodSymbol>(ReferenceEqualityComparer.Instance);
                var pending = new Stack<MethodSymbol>();
                pending.Push(method);
                while (pending.Count > 0)
                {
                    var current = pending.Pop();
                    if (!visited.Add(current))
                        continue;

                    if (IsDeclaredGhost(current))
                        return true;

                    if (GetBaseMethods(current) is { IsEmpty: false } overridden)
                    {
                        if (overridden.Any(p => IsGhost(p)))
                            return true;

                        continue;
                    }

                    var (usesGhostState, callees) = _ghostUses.GetOrAdd(current, FindGhostUses);
                    if (usesGhostState)
                        return true;

                    foreach (var callee in callees)
                        pending.Push(callee);
                }

                return false;
            }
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
        private BoundNode? BindBody(MethodSymbol method)
            => method is SourceMemberMethodSymbol { IsAbstract: false, IsExtern: false, IsImplicitlyDeclared: false } source && source.DeclaringCompilation == _compilation && source.TryGetBodyBinder() is { } binder
                ? binder.BindMethodBody(source.SyntaxNode, BindingDiagnosticBag.Discarded)
                : null;

        #region Contracts

        /// <summary>
        /// The contract comes from a reference, and it mentions something that only its own project can see: nothing can be proven
        /// about the callers.
        /// </summary>
        internal bool IsReadable(EffectiveContract contract)
            => !contract.Own.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && !_compilation.ContainsSyntaxTree(d.Location.SourceTree))
                && contract.BaseMethods.All(m => IsReadable(GetEffectiveContract(m)));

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

            // The arrow of a property comes after its contract.
            var syntax = (method.AssociatedSymbol ?? method).GetNonNullSyntaxNode();
            var resultType = GetResultType(method) is { HasType: true } type ? type : TypeWithAnnotations.Create(new ExtendedErrorTypeSymbol(_compilation, "result", arity: 0, errorInfo: null));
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
                                r.Otherwise is { } otherwise && !otherwise.Type.IsMissing ? bindGuardException(stateBinder, otherwise.Type) : null));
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

            // The guard creates the exception.
            TypeSymbol bindGuardException(Binder binder, TypeSyntax syntax)
            {
                var type = bindException(binder, syntax);
                if (syntax.Parent?.Parent is RequiresClauseSyntax guard)
                {
                    foreach (var variable in guard.Condition.DescendantNodes().OfType<SingleVariableDesignationSyntax>())
                        diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, variable.Location, "a condition with 'otherwise' cannot declare a variable");
                }

                if (!isOutOfBand && type is NamedTypeSymbol && !type.IsErrorType() && GetGuardConstructor(method, type) is null)
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, syntax.Location, $"'{type}' has no accessible constructor without parameter");

                return type;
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
        internal IEnumerable<(SyntaxList<ContractClauseSyntax> Clauses, Func<SyntaxNode, Binder> Scope)> GetClauses(MethodSymbol method)
        {
            if (method.DeclaringCompilation != _compilation)
                yield break;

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

        private readonly Lazy<ImmutableDictionary<SyntaxNode, SubsetType>> _subsetTypes;

        /// <summary>The type syntaxes that name a subset type, with its declaration. The symbols only know the base type.</summary>
        private readonly ConcurrentDictionary<SyntaxNode, SyntaxNode> _subsetTypeUses = new(ReferenceEqualityComparer.Instance);

        /// <summary>The declarations of the sources. The ones of the references are proven in their own project.</summary>
        internal IEnumerable<SubsetType> SubsetTypes => _subsetTypes.Value.Values.Where(t => _compilation.ContainsSyntaxTree(t.Syntax.SyntaxTree));

        /// <summary>
        /// Resolves a name that is not the one of an ordinary type: <c>integer</c>, or a subset type, which stands for its base type.
        /// </summary>
        internal TypeWithAnnotations LookupType(IdentifierNameSyntax node, Binder binder)
        {
            var name = node.Identifier.ValueText;
            if (name == "integer")
                return TypeWithAnnotations.Create(IntegerType);

            // Two assemblies can declare the same name: each one means its own type.
            foreach (var declaration in _subsetTypeDeclarations.Value.OrderBy(d => d.Syntax.SyntaxTree.FilePath == node.SyntaxTree.FilePath || areSources(d.Syntax, node) ? 0 : 1))
            {
                if (declaration.Syntax.Identifier.ValueText == name && isVisible(declaration.Namespace))
                {
                    _subsetTypeUses.TryAdd(node, declaration.Syntax);
                    return declaration.BaseType.Value;
                }
            }

            return default;

            bool areSources(SyntaxNode first, SyntaxNode second)
                => _compilation.ContainsSyntaxTree(first.SyntaxTree) && _compilation.ContainsSyntaxTree(second.SyntaxTree);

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
            => type is object && _subsetTypeUses.TryGetValue(type is QualifiedNameSyntax qualified ? qualified.Right : type, out var declaration)
                ? _subsetTypes.Value[declaration]
                : null;

        /// <summary>The subset type that the declaration of a symbol gives to it, or null.</summary>
        internal SubsetType? GetSubsetType(Symbol symbol)
        {
            var syntax = IsEnabled && _outOfBand.Value.Types.TryGetValue(symbol.OriginalDefinition, out var type) ? type : GetTypeSyntax(symbol);
            return GetSubsetType(symbol is MethodSymbol method && IsTaskMethod(method) ? syntax?.DescendantNodesAndSelf().OfType<TypeArgumentListSyntax>().FirstOrDefault()?.Arguments[0] : syntax);
        }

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
            => field ??= new(() => _compilation.SyntaxTrees.Concat(_referencedContracts.Value)
                .SelectMany(t => GetDeclarations<SubsetTypeDeclarationSyntax>(t.GetRoot()))
                .Select(d => (d, GetNamespace(d), new Lazy<TypeWithAnnotations>(() => GetScope(d).BindType(d.BaseType, BindingDiagnosticBag.Discarded))))
                .ToImmutableArray());

        private Binder GetScope(MemberDeclarationSyntax declaration)
            => _compilation.ContainsSyntaxTree(declaration.SyntaxTree)
                ? _compilation.GetBinderFactory(declaration.SyntaxTree).GetBinder(declaration)
                : GetReferencedScope(declaration.Parent!);

        private string GetNamespace(MemberDeclarationSyntax declaration)
        {
            for (Binder? current = GetScope(declaration); current is object; current = current.Next)
            {
                if (current is InContainerBinder { Container: NamespaceSymbol scope })
                    return GetFullName(scope);
            }

            return "";
        }

        private ImmutableDictionary<SyntaxNode, SubsetType> BindSubsetTypes()
            => _subsetTypeDeclarations.Value
                .GroupBy(d => d.Namespace + "." + d.Syntax.Identifier.ValueText)
                .SelectMany(g => g.Select((d, index) => BindSubsetType(d.Syntax, d.Namespace, isDuplicate: index > 0)))
                .ToImmutableDictionary<SubsetType, SyntaxNode>(t => t.Syntax);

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
