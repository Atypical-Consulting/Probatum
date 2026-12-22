// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>A part of a contract, with the member that declares it.</summary>
    /// <param name="Origin">The member whose parameters and type parameters the clause mentions, with its type arguments.</param>
    internal sealed record Clause<T>(T Content, MethodSymbol Origin);

    /// <summary>
    /// Everything that the callers of a member can rely on: its own clauses, and the ones of the members that it overrides or
    /// implements.
    /// </summary>
    internal sealed class EffectiveContract
    {
        public required MethodSymbol Method { get; init; }
        public required MemberContract Own { get; init; }
        public required bool IsSpecified { get; init; }

        /// <summary>The overridden and implemented members.</summary>
        public required ImmutableArray<MethodSymbol> BaseMethods { get; init; }
        public required ImmutableArray<Clause<Precondition>> Requires { get; init; }
        public required ImmutableArray<Clause<BoundExpression>> Ensures { get; init; }
        public required ImmutableArray<Clause<ExceptionalPostcondition>> Throws { get; init; }
        public required ImmutableArray<Clause<BoundExpression>> Modifies { get; init; }
        public required ImmutableArray<Clause<BoundExpression>> Reads { get; init; }
        public required ImmutableArray<Clause<BoundExpression>> Decreases { get; init; }
        public required bool HasDecreasesStar { get; init; }
    }

    internal sealed partial class ContractManager
    {
        /// <param name="method">A definition, or a method with its type arguments.</param>
        internal EffectiveContract GetEffectiveContract(MethodSymbol method)
        {
            var own = GetContract(method);
            var baseMethods = GetBaseMethods(method);
            var inherited = baseMethods.SelectAsArray(GetEffectiveContract);

            // A precondition can be weaker, so that the one of the override replaces the one of the base. The other rules are
            // checked when the override is verified.
            return new EffectiveContract
            {
                Method = method,
                Own = own,
                BaseMethods = baseMethods,
                IsSpecified = own.IsSpecified || inherited.Any(c => c.IsSpecified),
                Requires = ownOrInherited(own.Requires, c => c.Requires),
                Ensures = [.. inherited.SelectMany(c => c.Ensures), .. own.Ensures.Select(c => new Clause<BoundExpression>(c, method))],
                Throws = ownOrInherited(own.Throws, c => c.Throws),
                Modifies = ownOrInherited(own.Modifies, c => c.Modifies),
                Reads = ownOrInherited(own.Reads, c => c.Reads),
                Decreases = inherited is [{ Decreases: { IsEmpty: false } measure }, ..] ? measure : own.Decreases.SelectAsArray(c => new Clause<BoundExpression>(c, method)),
                HasDecreasesStar = own.DecreasesStar is object || inherited.Any(c => c.HasDecreasesStar),
            };

            ImmutableArray<Clause<T>> ownOrInherited<T>(ImmutableArray<T> clauses, Func<EffectiveContract, ImmutableArray<Clause<T>>> select)
                => clauses.IsEmpty ? ((IEnumerable<EffectiveContract>)inherited).SelectMany(c => select(c)).ToImmutableArray() : clauses.SelectAsArray(c => new Clause<T>(c, method));
        }

        /// <summary>
        /// The members that this one overrides or implements directly, the <c>static abstract</c> members of the interfaces included. A
        /// member that a type inherits from a base class and that implements an interface of the type is refused by <c>CheckType</c>,
        /// unless the base class implements the interface itself.
        /// </summary>
        private static ImmutableArray<MethodSymbol> GetBaseMethods(MethodSymbol method)
        {
            var result = ImmutableArray.CreateBuilder<MethodSymbol>();
            if (method.OverriddenMethod is { } overridden)
                result.Add(overridden);

            if (method.ContainingType.IsInterface || method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor)
                return result.ToImmutable();

            foreach (var @interface in method.ContainingType.AllInterfacesNoUseSiteDiagnostics)
            {
                foreach (var member in @interface.GetMembers())
                {
                    if (member is MethodSymbol candidate
                        && (candidate.Name == method.Name || method.IsExplicitInterfaceImplementation)
                        && method.ContainingType.FindImplementationForInterfaceMember(candidate) is MethodSymbol implementation
                        && implementation.OriginalDefinition == (object)method.OriginalDefinition)
                    {
                        result.Add(candidate.Arity == 0 ? candidate : candidate.Construct(method.TypeArgumentsWithAnnotations));
                    }
                }
            }

            return result.ToImmutable();
        }

        #region Recursion

        /// <summary>The methods that are called by a body or a contract.</summary>
        private sealed class CalleeCollector : ContractTreeWalker
        {
            internal HashSet<MethodSymbol> Callees { get; } = new(ReferenceEqualityComparer.Instance);

            private void Add(MethodSymbol? method)
            {
                if (method is object)
                    Callees.Add(method.OriginalDefinition);
            }

            public override BoundNode? VisitCall(BoundCall node)
            {
                Add(node.Method);
                return base.VisitCall(node);
            }

            public override BoundNode? VisitObjectCreationExpression(BoundObjectCreationExpression node)
            {
                Add(node.Constructor);
                return base.VisitObjectCreationExpression(node);
            }

            public override BoundNode? VisitPropertyAccess(BoundPropertyAccess node)
            {
                Add(node.PropertySymbol.GetOwnOrInheritedGetMethod());
                Add(node.PropertySymbol.GetOwnOrInheritedSetMethod());
                return base.VisitPropertyAccess(node);
            }

            public override BoundNode? VisitIndexerAccess(BoundIndexerAccess node)
            {
                Add(node.Indexer.GetOwnOrInheritedGetMethod());
                Add(node.Indexer.GetOwnOrInheritedSetMethod());
                return base.VisitIndexerAccess(node);
            }

            public override BoundNode? Visit(BoundNode? node)
            {
                if (node is BoundBinaryOperator binary)
                    Add(binary.BinaryOperatorMethod);

                return base.Visit(node);
            }

            protected override void BeforeVisitingSkippedBoundBinaryOperatorChildren(BoundBinaryOperator node) => Add(node.BinaryOperatorMethod);

            public override BoundNode? VisitUnaryOperator(BoundUnaryOperator node)
            {
                Add(node.MethodOpt);
                return base.VisitUnaryOperator(node);
            }
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<MethodSymbol, ImmutableArray<MethodSymbol>> _callees = new(ReferenceEqualityComparer.Instance);
        private Dictionary<MethodSymbol, List<MethodSymbol>>? _lazyOverrides;

        /// <summary>The methods that the member can call, directly or by a virtual call.</summary>
        private ImmutableArray<MethodSymbol> GetCallees(MethodSymbol method)
        {
            return _callees.GetOrAdd(method, collect);

            ImmutableArray<MethodSymbol> collect(MethodSymbol method)
            {
                var collector = new CalleeCollector();
                var contract = GetContract(method);
                foreach (var condition in contract.Requires.Select(r => r.Condition)
                    .Concat(contract.Ensures).Concat(contract.Throws.Select(t => t.Condition)).Concat(contract.Modifies).Concat(contract.Reads).Concat(contract.Decreases))
                {
                    collector.Visit(condition);
                }

                collector.Visit(BindBody(method));
                var overrides = GetOverrides();
                var callees = collector.Callees.SelectMany(c => overrides.TryGetValue(c, out var list) ? [c, .. list] : (IEnumerable<MethodSymbol>)[c]);

                // The body is hidden: it can call everything that this compilation overrides.
                if (IsCallingOverridable(method))
                    callees = callees.Concat(overrides.Where(o => o.Key.DeclaringCompilation != _compilation).SelectMany(o => o.Value));

                return callees.Distinct().ToImmutableArray();
            }
        }

        /// <summary>The reference that declares the member says that it can call back the assemblies that use it.</summary>
        private bool IsCallingOverridable(MethodSymbol method)
            => _outOfBand.Value.TryGetMember(method, out var member) && member.CallsOverridable;

        /// <summary>
        /// The member can call a member that another assembly overrides. This assembly could call the member from there, and only
        /// its own verification can see this recursion.
        /// </summary>
        internal bool CallsOverridable(MethodSymbol method)
            => Reach(method.OriginalDefinition, m => GetCallees(m)).SelectMany(m => GetCallees(m)).Any(m => IsCallingOverridable(m) || IsOverridableByReferences(m));

        private static bool IsOverridableByReferences(MethodSymbol method)
            => (method.IsVirtual || method.IsAbstract || method.IsOverride) && !method.IsSealed && !method.ContainingType.IsSealed
                && AccessCheck.IsEffectivelyPublicOrInternal(method, out _);

        /// <summary>The overrides and the implementations of each member that the source declares.</summary>
        private Dictionary<MethodSymbol, List<MethodSymbol>> GetOverrides()
        {
            if (_lazyOverrides is object)
                return _lazyOverrides;

            var result = new Dictionary<MethodSymbol, List<MethodSymbol>>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<NamespaceOrTypeSymbol>();
            pending.Push(_compilation.SourceModule.GlobalNamespace);
            while (pending.Count > 0)
            {
                foreach (var member in pending.Pop().GetMembersUnordered())
                {
                    if (member is NamespaceOrTypeSymbol container)
                    {
                        pending.Push(container);
                    }
                    else if (member is MethodSymbol method)
                    {
                        foreach (var parent in GetBaseMethods(method))
                        {
                            if (!result.TryGetValue(parent.OriginalDefinition, out var list))
                                result.Add(parent.OriginalDefinition, list = []);

                            list.Add(method);
                        }
                    }
                }
            }

            return _lazyOverrides = result;
        }

        /// <summary>The methods that can call the member again while it is running, including itself. Empty when it is not recursive.</summary>
        internal ImmutableHashSet<MethodSymbol> GetRecursionGroup(MethodSymbol method)
        {
            method = method.OriginalDefinition;
            var callers = new Dictionary<MethodSymbol, List<MethodSymbol>>(ReferenceEqualityComparer.Instance);
            Reach(method, caller =>
            {
                var callees = GetCallees(caller).WhereAsArray(c => c.DeclaringCompilation == _compilation || IsCallingOverridable(c));
                foreach (var callee in callees)
                {
                    if (!callers.TryGetValue(callee, out var list))
                        callers.Add(callee, list = []);

                    list.Add(caller);
                }

                return callees;
            });

            return callers.ContainsKey(method)
                ? Reach(method, callee => callers.TryGetValue(callee, out var list) ? list : []).ToImmutableHashSet<MethodSymbol>(ReferenceEqualityComparer.Instance)
                : [];
        }

        /// <summary>The member, and the ones that can be reached from it.</summary>
        private static HashSet<MethodSymbol> Reach(MethodSymbol start, Func<MethodSymbol, IEnumerable<MethodSymbol>> next)
        {
            var visited = new HashSet<MethodSymbol>(ReferenceEqualityComparer.Instance) { start };
            var pending = new Stack<MethodSymbol>(visited);
            while (pending.Count > 0)
            {
                foreach (var method in next(pending.Pop()))
                {
                    if (visited.Add(method))
                        pending.Push(method);
                }
            }

            return visited;
        }

        #endregion
    }
}
