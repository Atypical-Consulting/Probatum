// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The pure members are functions of the logic, known by their contract and by their body.
    internal sealed partial class Logic
    {
        /// <summary>A pure member with given type arguments.</summary>
        internal sealed class PureFunction
        {
            public required string Name { get; init; }
            public required MethodSymbol Method { get; init; }
            public required EffectiveContract Contract { get; init; }
            public required Sort Result { get; init; }

            /// <summary>The value depends on the state of the objects that it receives.</summary>
            public required bool HasHeap { get; init; }
        }

        private static readonly Variable s_fuel = new("fuel", Fuel);

        private readonly Dictionary<MethodSymbol, PureFunction> _functions = new(Symbols.SymbolEqualityComparer.IgnoringNullable);
        private readonly Queue<PureFunction> _pendingFunctions = new();

        /// <summary>
        /// The functions that can call the member being verified. What is known of a call to one of them is only assumed once the
        /// call is proven to terminate: the member would be used to prove itself otherwise.
        /// </summary>
        internal ImmutableHashSet<MethodSymbol> VerifiedGroup { get; set; } = [];

        private static Expr CreateFuel(int depth)
        {
            var result = Expr.Apply("fuel.zero", Fuel);
            for (int i = 0; i < depth; i++)
                result = Expr.Apply("fuel.succ", Fuel, result);

            return result;
        }

        internal PureFunction GetFunction(MethodSymbol method, SyntaxNode? syntax)
        {
            if (_functions.TryGetValue(method, out var function))
                return function;

            var contract = _contracts.GetEffectiveContract(method);
            if (!_contracts.IsReadable(contract))
                throw UnreadableContract(syntax, method);

            var arguments = method.ContainingType.TypeArgumentsWithAnnotationsNoUseSiteDiagnostics.Concat(method.TypeArgumentsWithAnnotations);
            var name = $"{method.ContainingType.Name}.{(method.AssociatedSymbol ?? method).Name}{(arguments.IsEmpty ? "" : $"[{string.Join(";", arguments.Select(a => GetTypeName(a.Type)))}]")}";
            var sorts = method.Parameters.SelectAsArray(p => GetSort(p.Type, syntax));
            function = new PureFunction
            {
                Name = GetName(name, method),
                Method = method,
                Contract = contract,
                Result = GetSort(method.ReturnType, syntax),
                HasHeap = !method.IsStatic && GetSort(method.ContainingType) == Ref || !contract.Reads.IsEmpty || sorts.Any(containsReference),
            };
            _functions.Add(method, function);
            Program.Functions.Add(new Function(function.Name, GetParameters(function, hasFuel: true).SelectAsArray(p => p.Sort), function.Result));
            _pendingFunctions.Enqueue(function);
            return function;

            static bool containsReference(Sort sort) => sort == Ref || sort == Span || sort.Arguments.Any(containsReference) || sort.Name.StartsWith("Tuple[", StringComparison.Ordinal) || sort.Name.StartsWith("Nullable[", StringComparison.Ordinal);
        }

        internal static UnsupportedConstructException UnreadableContract(SyntaxNode? syntax, MethodSymbol method)
            => new(syntax, $"the contract of '{method.AssociatedSymbol ?? method}', which mentions something that its assembly hides,");

        /// <summary>The variables that the axioms of a function quantify.</summary>
        private ImmutableArray<Variable> GetParameters(PureFunction function, bool hasFuel)
        {
            var method = function.Method;
            return
            [
                .. hasFuel ? [s_fuel] : ImmutableArray<Variable>.Empty,
                .. function.HasHeap ? [s_heap] : ImmutableArray<Variable>.Empty,
                .. method.IsStatic ? [] : ImmutableArray.Create(new Variable("this", GetSort(method.ContainingType))),
                .. method.Parameters.Select(p => new Variable("p." + p.Ordinal, GetSort(p.Type))),
            ];
        }

        private static ImmutableArray<Expr> GetArguments(PureFunction function, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
            => [.. function.HasHeap ? [heap] : ImmutableArray<Expr>.Empty, .. instance is null ? [] : ImmutableArray.Create(instance), .. arguments];

        /// <summary>The value of a call to a pure member.</summary>
        internal Expr Call(SyntaxNode? syntax, MethodSymbol method, Expr? instance, ImmutableArray<Expr> arguments, Scope scope)
        {
            if (!_contracts.IsPure(method))
                throw new UnsupportedConstructException(syntax, $"a call to '{method}' inside of this expression");

            if (method.Parameters.Any(p => p.RefKind is not (RefKind.None or RefKind.In)))
                throw new UnsupportedConstructException(syntax, "a 'ref' argument of a pure method");

            var function = GetFunction(method, syntax);
            var definition = method.OriginalDefinition;
            var fuel = scope.FueledGroup.Contains(definition) ? scope.Fuel!
                : CreateFuel(scope.Revealed.Contains(definition) ? Math.Max(2, _contracts.GetFuel(method)) : _contracts.GetFuel(method));
            return Expr.Apply(function.Name, function.Result, [fuel, .. GetArguments(function, scope.Heap, instance, arguments)]);
        }

        /// <summary>The call has been proven to terminate, so that its contract and its definition are known.</summary>
        internal Expr CanCall(MethodSymbol method, SyntaxNode? syntax, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
            => CanCall(GetFunction(method, syntax), GetArguments(GetFunction(method, syntax), heap, instance, arguments));

        private Expr CanCall(PureFunction function, ImmutableArray<Expr> arguments)
        {
            var name = function.Name + "#terminates";
            return Expr.Apply(name, Declare(name, arguments.SelectAsArray(a => a.Sort), Sort.Bool), arguments);
        }

        /// <summary>The state in which the clauses of a contract are evaluated.</summary>
        internal Scope CreateScope(MethodSymbol origin, Expr heap, Expr oldHeap, Expr? instance, ImmutableArray<Expr> arguments, Expr? result = null, ImmutableArray<Expr> oldArguments = default)
        {
            var scope = new Scope { Heap = heap, OldHeap = oldHeap, This = instance, TypeMap = origin.TypeSubstitution };
            var contract = _contracts.GetContract(origin);
            for (int i = 0; i < arguments.Length; i++)
                scope = scope.With(contract.Method.Parameters[i], arguments[i]);

            // The member can assign its parameters that are references.
            if (!oldArguments.IsDefault)
                scope = scope with { OldVariables = scope.Variables.SetItems(contract.Method.Parameters.Zip(oldArguments, (p, a) => KeyValuePair.Create((Symbol)p, a))) };

            return result is null ? scope : scope.With(contract.Result, result);
        }

        /// <summary>Adds the axioms of the functions that the program uses, and of the ones that these axioms use.</summary>
        internal void Complete()
        {
            while (_pendingFunctions.Count + _pendingInvariants.Count > 0)
            {
                if (_pendingFunctions.Count > 0)
                    AddAxioms(_pendingFunctions.Dequeue());
                else
                    AddInvariantAxioms(_pendingInvariants.Dequeue());
            }
        }

        private void AddAxioms(PureFunction function)
        {
            var method = function.Method;
            var definition = method.OriginalDefinition;
            var parameters = GetParameters(function, hasFuel: false);
            var values = parameters.SelectAsArray(p => (Expr)p);
            Expr heap = s_heap;
            var arguments = parameters.Where(p => p.Name.StartsWith("p.", StringComparison.Ordinal)).Select(p => (Expr)p).ToImmutableArray();
            Expr? instance = method.IsStatic ? null : parameters[function.HasHeap ? 1 : 0];
            var result = apply(s_fuel);

            // A value of the function only matters for the arguments that its callers are allowed to give.
            var guard = Expr.And(
            [
                function.HasHeap ? IsGood(heap) : Expr.True,
                VerifiedGroup.Contains(definition) ? CanCall(function, values) : Expr.True,
                .. GetArgumentFacts(method, function.HasHeap ? heap : null, instance, arguments),
                .. GetRequiredInvariants(method, heap, instance, arguments),
                .. function.Contract.Requires.Select(r => Translate(r.Content.Condition, CreateScope(r.Origin, heap, heap, instance, arguments))),
            ]);

            // The depth of the unfolding does not change the value.
            var deeper = apply(Expr.Apply("fuel.succ", Fuel, s_fuel));
            Program.Axioms.Add(Expr.ForAll([s_fuel, .. parameters], Expr.Equal(deeper, result), [deeper]));

            // The contract.
            var facts = Expr.And(
            [
                GetFacts(result, _contracts.GetResultType(method), function.HasHeap ? heap : null),
                _contracts.GetSubsetType(method) is { } subset ? GetSubsetCondition(subset, result) : Expr.True,
                .. GetEnsuredInvariants(method, heap, heap, instance: null, arguments, result),
                .. function.Contract.Ensures.Select(e => Translate(e.Content, CreateScope(e.Origin, heap, heap, instance, arguments, result))),
            ]);
            if (facts != Expr.True)
                Program.Axioms.Add(Expr.ForAll([s_fuel, .. parameters], Expr.Implies(guard, facts), [result]));

            // The definition. A virtual member is only known by its contract, because an override can have another body.
            if (!IsOverridable(method) && _contracts.GetPureBody(method) is { HasAnyErrors: false } body)
            {
                var group = _contracts.GetRecursionGroup(method);
                var scope = CreateScope(method, heap, heap, instance, arguments) with { Fuel = s_fuel, FueledGroup = group, IsCompiled = !_contracts.IsGhost(method) };
                try
                {
                    // The contract binds the parameters of the definition part of a partial method, and the body the ones of the other part.
                    for (int i = 0; i < arguments.Length; i++)
                        scope = scope.With(definition.Parameters[i], arguments[i]);

                    _remainingPaths = 64;
                    if (GetValue(body.Statements, scope) is { } value && value.Sort == function.Result)
                        Program.Axioms.Add(Expr.ForAll([s_fuel, .. parameters], Expr.Implies(guard, Expr.Equal(deeper, value)), [deeper]));
                }
                catch (UnsupportedConstructException)
                {
                    // The error is reported when the function itself is verified. Without definition, less is proven.
                }
            }

            // The frame: the value is the same in two heaps where the objects that the function reads are the same.
            if (function.HasHeap)
            {
                var other = new Variable("h'", Heap);
                var reference = CreateBoundVariable("r", Ref);
                var field = CreateBoundVariable("f", Field);
                var left = ReadBox(heap, reference, field);
                var right = ReadBox(other, reference, field);
                var unchanged = Expr.ForAll(
                    [reference, field], Expr.Implies(IsIn(reference, field, GetReads(function.Contract, heap, instance, arguments)), Expr.Equal(left, right)), [left], [right]);
                var otherResult = result.Substitute(v => v.Equals(heap) ? other : null);
                var isAllocated = parameters.Where(p => p.Sort == Ref || p.Sort == Span).Select(p => Expr.And(IsAllocated(heap, GetObject(p)), IsAllocated(other, GetObject(p))));
                Program.Axioms.Add(Expr.ForAll(
                    [s_fuel, .. parameters, other],
                    Expr.Implies(Expr.And([IsGood(heap), IsGood(other), .. isAllocated, unchanged]), Expr.Equal(result, otherResult)),
                    [result, otherResult]));
            }

            Expr apply(Expr fuel) => Expr.Apply(function.Name, function.Result, [fuel, .. values]);
        }

        private static bool IsOverridable(MethodSymbol method)
            => (method.IsVirtual || method.IsAbstract || method.IsOverride) && !method.IsSealed && !method.ContainingType.IsSealed;

        /// <summary>What the types of the parameters say of the arguments.</summary>
        internal IEnumerable<Expr> GetArgumentFacts(MethodSymbol method, Expr? heap, Expr? instance, ImmutableArray<Expr> arguments)
        {
            if (instance is not null)
                yield return GetFacts(instance, TypeWithAnnotations.Create(method.ContainingType, NullableAnnotation.NotAnnotated), heap);

            foreach (var parameter in method.Parameters)
            {
                yield return GetFacts(arguments[parameter.Ordinal], ContractManager.GetInputType(parameter), heap);
                if (_contracts.GetSubsetType(parameter) is { } subset)
                    yield return GetSubsetCondition(subset, arguments[parameter.Ordinal]);
            }
        }

        /// <summary>The objects that a pure member can read, as objects and as sets of objects.</summary>
        internal ImmutableArray<Expr> GetReads(EffectiveContract contract, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
            =>
            [
                .. instance?.Sort == Ref || instance?.Sort == Span ? [GetFrameItem(heap, instance, contract.Method.ContainingType)] : ImmutableArray<Expr>.Empty,
                .. contract.Reads.Select(r => GetFrameItem(heap, Translate(r.Content, CreateScope(r.Origin, heap, heap, instance, arguments)), r.Content.Type)),
            ];

        /// <summary>An object or a span belongs to a frame, whose items are objects, sets of objects and spans.</summary>
        internal static Expr IsIn(Expr reference, ImmutableArray<Expr> frame)
            => Expr.Or(frame.Select(item =>
                item.Sort == Span ? reference.Sort == Span ? IsPartOf(reference, item) : Expr.False
                : item.Sort == Ref ? Expr.Equal(GetObject(reference), item)
                : IsIn(GetObject(reference), item)));

        internal Expr GetSubsetCondition(SubsetType subset, Expr value)
        {
            var condition = Translate(subset.Condition, new Scope { Heap = s_heap, OldHeap = s_heap }.With(subset.Value, value));
            return _contracts.GetSubsetType(subset.Syntax.BaseType) is { } parent ? Expr.And(GetSubsetCondition(parent, value), condition) : condition;
        }

        #region Bodies

        private int _remainingPaths;

        /// <summary>The value that a list of statements returns, or null when it is not a simple expression.</summary>
        private Expr? GetValue(IEnumerable<BoundStatement> statements, Scope scope)
        {
            var pending = ImmutableStack.CreateRange(statements.Reverse());
            while (!pending.IsEmpty)
            {
                pending = pending.Pop(out var statement);
                switch (statement)
                {
                    case BoundReturnStatement { ExpressionOpt: { } value }:
                        return --_remainingPaths < 0 ? null : Translate(value, scope);

                    case BoundIfStatement conditional:
                        var condition = Translate(conditional.Condition, scope);
                        var consequence = GetValue([conditional.Consequence, .. pending], scope);
                        var alternative = consequence is null ? null : GetValue(conditional.AlternativeOpt is null ? pending : [conditional.AlternativeOpt, .. pending], scope);
                        return alternative is null ? null : Expr.If(condition, consequence!, alternative);

                    case BoundBlock block:
                        foreach (var inner in block.Statements.Reverse())
                            pending = pending.Push(inner);

                        break;

                    case BoundLocalDeclaration { InitializerOpt: { } initializer } declaration:
                        scope = scope.With(declaration.LocalSymbol, Translate(initializer, scope));
                        break;

                    case BoundLocalDeclaration:
                        break;

                    case BoundExpressionStatement { Expression: BoundAssignmentOperator { Left: BoundLocal or BoundParameter, IsRef: false } assignment }:
                        scope = scope.With(assignment.Left.ExpressionSymbol!, Translate(assignment.Right, scope));
                        break;

                    // A proof does not change the value.
                    case BoundContractStatement { Content: GhostStatementContent { Statement: BoundLocalDeclaration declaration } }:
                        pending = pending.Push(declaration);
                        break;

                    case BoundContractStatement { Content: RevealContent reveal }:
                        scope = scope with { Revealed = scope.Revealed.Add(reveal.Function.OriginalDefinition) };
                        break;

                    case BoundContractStatement { Content: AssertContent or AssumeContent or CalcContent or ForAllStatementContent }:
                        break;

                    case BoundContractStatement { Content: GhostStatementContent { Statement: BoundExpressionStatement { Expression: BoundCall } } }:
                        break;

                    default:
                        return null;
                }
            }

            return null;
        }

        #endregion

        #region Closures

        internal static readonly Sort Closure = new("Closure");

        private Expr GetComprehension(SyntaxKind kind, Variable variable, Expr low, Expr high, Expr body)
        {
            if (kind == SyntaxKind.CountExpression)
                body = Expr.If(body, Expr.Int(1), Expr.Int(0));

            var closure = CreateClosure("closure", Closure, [variable], body, (c, v) => Expr.Apply("closure.at", Sort.Int, c, v[0]));
            return kind switch
            {
                SyntaxKind.MinExpression => Expr.Apply("min", Sort.Int, closure, low, high),
                SyntaxKind.MaxExpression => Expr.Apply("max", Sort.Int, closure, low, high),
                // Every term of a short range with constant bounds is visible.
                _ => Expr.Apply("sum.unfold", Sort.Int, CreateFuel(int.TryParse((low as Literal)?.Text, out int first) && int.TryParse((high as Literal)?.Text, out int last) && (long)last - first is >= 2 and <= 20 ? last - first + 1 : 2), closure, low, high),
            };
        }

        /// <summary>
        /// A constant that stands for the function <c>variables => body</c>. The parts of the body that do not depend on the
        /// variables become parameters, so that two texts with the same form give the same function.
        /// </summary>
        private Expr CreateClosure(string prefix, Sort sort, ImmutableArray<Variable> variables, Expr body, Func<Expr, ImmutableArray<Expr>, Expr> apply)
        {
            var local = variables.Concat(body.DescendantsAndSelf().OfType<Quantifier>().SelectMany(q => q.Variables)).ToImmutableHashSet();
            var arguments = new List<Expr>();
            var canonical = variables.Select((v, i) => (Variable: v, Canonical: new Variable($"x{i}", v.Sort))).ToImmutableDictionary(p => p.Variable, p => (Expr)p.Canonical);
            var pattern = body.Rewrite(e =>
            {
                if (e is Variable variable && canonical.TryGetValue(variable, out var replacement))
                    return replacement;

                if (e is Literal or Application { Arguments.IsEmpty: true } || e.DescendantsAndSelf().OfType<Variable>().Any(local.Contains))
                    return null;

                int index = arguments.IndexOf(e);
                if (index < 0)
                {
                    index = arguments.Count;
                    arguments.Add(e);
                }

                return new Variable($"a{index}", e.Sort);
            });

            var key = $"{prefix}[{string.Join(";", variables.Select(v => Mangle(v.Sort)))}=>{pattern}]";
            if (!_closures.TryGetValue(key, out var name))
            {
                name = GetName($"{prefix}#{_closures.Count}", key);
                _closures.Add(key, name);
                var parameters = arguments.Select((a, i) => new Variable($"a{i}", a.Sort)).ToImmutableArray();
                Program.Functions.Add(new Function(name, parameters.SelectAsArray(p => p.Sort), sort));
                var closure = Expr.Apply(name, sort, parameters.SelectAsArray(p => (Expr)p));
                var items = variables.SelectAsArray(v => (Variable)canonical[v]);
                var value = apply(closure, items.SelectAsArray(i => (Expr)i));

                // A fact about a[i] is a fact about the function at i.
                var triggers = TriggerFinder.Find(items, pattern).SelectAsArray(t => parameters.IsEmpty ? t : t.Insert(0, closure));
                Program.Axioms.Add(Expr.ForAll([.. parameters, .. items], Expr.Equal(value, pattern), [[value], .. triggers]));
                if (sort == Ref)
                {
                    Program.Axioms.Add(Expr.ForAll([.. parameters, s_heap], IsAllocated(s_heap, closure), [IsAllocated(s_heap, closure)]));
                    Program.Axioms.Add(Expr.ForAll(parameters, Expr.Not(Expr.Equal(closure, Null)), [closure]));
                }
            }

            return Expr.Apply(name, sort, arguments.ToImmutableArray());
        }

        private readonly Dictionary<string, string> _closures = new(StringComparer.Ordinal);

        /// <summary>A lambda given to a parameter <c>pure Func</c>. Its value at a point can depend on the heap where it is called.</summary>
        private Expr TranslateLambda(BoundLambda node, Scope scope)
        {
            var heap = CreateBoundVariable("h", Heap);
            var variables = node.Symbol.Parameters.SelectAsArray(p => CreateBoundVariable(p.Name, GetSort(scope.Substitute(p.Type), node.Syntax)));
            if (GetLambdaBody(node) is not { } body)
                throw Unsupported(node, "a lambda that is not a simple expression");

            var value = Translate(body, BindLambda(node, heap, variables, scope));
            return CreateClosure("lambda", Ref, [heap, .. variables], value, (c, v) => Invoke(v[0], c, v.RemoveAt(0), value.Sort));
        }

        internal static Scope BindLambda(BoundLambda node, Expr heap, ImmutableArray<Variable> variables, Scope scope)
        {
            scope = scope with { Heap = heap };
            for (int i = 0; i < variables.Length; i++)
                scope = scope.With(node.Symbol.Parameters[i], variables[i]);

            return scope;
        }

        internal static BoundExpression? GetLambdaBody(BoundLambda node)
            => node.Body.Statements is [BoundReturnStatement { ExpressionOpt: { } value }] ? value : null;

        #endregion
    }
}
