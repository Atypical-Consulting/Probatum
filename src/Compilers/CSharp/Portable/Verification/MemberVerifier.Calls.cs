// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The contracts of the callees, the frames and the termination.
    internal sealed partial class MemberVerifier
    {
        #region Preconditions

        /// <summary>Nothing is known of a member without contract.</summary>
        private bool RequireContract(BoundExpression node, MethodSymbol method)
        {
            if (method.MethodKind != MethodKind.DelegateInvoke && _contracts.GetEffectiveContract(method) is { IsSpecified: true } contract)
                return _contracts.IsReadable(contract) ? true : throw Logic.UnreadableContract(node.Syntax, method);

            Reject(VerificationDiagnostic.MissingContract, node.Syntax.Location, method.AssociatedSymbol ?? method);
            return false;
        }

        private void CheckPureCall(BoundExpression node, MethodSymbol method, BoundExpression? receiver, ImmutableArray<BoundExpression> arguments, Scope scope, Context context)
        {
            method = scope.Substitute(method);
            if (!RequireContract(node, method))
                return;

            var instance = receiver is null ? null : _logic.Translate(receiver, scope);
            var values = arguments.SelectAsArray(a => _logic.Translate(a, scope));
            var contract = _contracts.GetEffectiveContract(method);
            CheckCall(node, contract, instance, values, arguments, scope, context);

            if (_isPure && !_isPostcondition && !context.IsLambda)
            {
                foreach (var item in _logic.GetReads(contract, scope.Heap, instance, values))
                    CheckFrameItem(item, r => Logic.IsIn(r, GetOwnReads()), VerificationDiagnostic.ReadsViolation, node, context);
            }

            if (_group.Contains(method.OriginalDefinition) && _contracts.IsPure(method) && !IsCallToItself(method, instance, values))
            {
                var canCall = _logic.CanCall(method, node.Syntax, scope.Heap, instance, values);
                Assume(context.Close(canCall, hasTrigger: true));
            }
        }

        /// <summary>
        /// A type argument that can be null is refused for a type parameter whose constraints exclude null. C# only warns, and the
        /// callee dereferences a value of that type parameter once it is proved not to be the value that the type argument excludes.
        /// </summary>
        private static void CheckTypeArguments(BoundExpression node, MethodSymbol method)
        {
            check(method.OriginalDefinition.TypeParameters, method.TypeArgumentsWithAnnotations);
            for (var type = method.ContainingType; type is not null; type = type.ContainingType)
                check(type.OriginalDefinition.TypeParameters, type.TypeArgumentsWithAnnotationsNoUseSiteDiagnostics);

            void check(ImmutableArray<TypeParameterSymbol> parameters, ImmutableArray<TypeWithAnnotations> arguments)
            {
                for (int i = 0; i < parameters.Length; i++)
                {
                    var argument = arguments[i];
                    if (parameters[i].IsNotNullable == true
                        && (argument.NullableAnnotation.IsAnnotated() || argument.Type.IsNullableType() || argument.Type is TypeParameterSymbol { IsValueType: false, IsNotNullable: not true }))
                        throw Logic.Unsupported(node, $"the type argument '{argument}', which can be null, of a type parameter whose constraints exclude null");
                }
            }
        }

        /// <summary>What every caller must prove: the types, the preconditions and the termination.</summary>
        private void CheckCall(
            BoundExpression node, EffectiveContract contract, Expr? instance, ImmutableArray<Expr> arguments, ImmutableArray<BoundExpression> nodes, Scope scope, Context context)
        {
            var method = contract.Method;
            CheckTypeArguments(node, method);
            for (int i = 0; i < arguments.Length; i++)
            {
                // The callee writes a reference argument with the type of its parameter.
                if (method.Parameters[i].RefKind != RefKind.None && nodes[i].Type is { } type)
                    CheckNullableView(nodes[i], scope.Substitute(method.Parameters[i].Type), scope.Substitute(type));

                if (method.Parameters[i].RefKind != RefKind.Out)
                    CheckArgument(nodes[i], arguments[i], method.Parameters[i], method, context);
            }

            // The invariant gives their meaning to the other preconditions.
            foreach (var invariant in _logic.GetRequiredInvariants(method, scope.Heap, instance, arguments))
                Check(invariant, VerificationDiagnostic.InvariantMightNotHoldAtCall, node, context, method.ContainingType);

            foreach (var clause in contract.Requires)
            {
                var condition = _logic.Translate(clause.Content.Condition, _logic.CreateScope(clause.Origin, scope.Heap, scope.Heap, instance, arguments) with { Revealed = scope.Revealed });
                Check(condition, VerificationDiagnostic.PreconditionMightNotHold, node.Syntax.Location, context, clause.Content.Condition.Syntax.Location, method.AssociatedSymbol ?? method);
            }

            CheckTermination(node, contract, scope.Heap, instance, arguments, context);
        }

        /// <summary>The types of the parameters are preconditions too.</summary>
        private void CheckArgument(BoundExpression node, Expr value, ParameterSymbol parameter, MethodSymbol method, Context context)
            => CheckValue(
                node, value, ContractManager.GetInputType(parameter), _contracts.GetSubsetType(parameter), CurrentScope, context,
                VerificationDiagnostic.PreconditionMightNotHold, method.AssociatedSymbol ?? method);

        #endregion

        #region Termination

        private ImmutableArray<Expr> _measure = [];

        private void SetMeasure() => _measure = GetMeasure(_contract, s_oldHeap, CurrentScope.This, EntryArguments);

        /// <summary>The numbers that decrease at each recursive call, in lexicographic order.</summary>
        private ImmutableArray<Expr> GetMeasure(EffectiveContract contract, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
            => contract.Decreases.IsEmpty
                ? arguments.Select(GetSize).OfType<Expr>().ToImmutableArray()
                : contract.Decreases.SelectAsArray(c => GetSize(_logic.Translate(c.Content, _logic.CreateScope(c.Origin, heap, heap, instance, arguments))) ?? throw Logic.Unsupported(c.Content, "this type of measure"));

        /// <summary>A natural number that measures a value, or null for a value without size. An integer measures itself.</summary>
        private Expr? GetSize(Expr value) => value.Sort.Name switch
        {
            "Int" => value,
            "Bool" => Expr.If(value, Expr.Int(1), Expr.Int(0)),
            "Str" => Logic.StringLength(value),
            "Seq" => Logic.SequenceLength(value),
            "Set" => Expr.Apply($"set.count<{value.Sort.Arguments[0]}>", Sort.Int, value),
            "Multiset" => Expr.Apply($"multiset.count<{value.Sort.Arguments[0]}>", Sort.Int, value),
            "Map" => Expr.Apply($"set.count<{value.Sort.Arguments[0]}>", Sort.Int, Logic.MapKeys(value)),
            _ => _logic.GetRank(value),
        };

        /// <summary>
        /// The new measure is smaller in lexicographic order. A measure that is a prefix of another one is the greatest of the two:
        /// the order has no infinite descent, because the lengths are bounded.
        /// </summary>
        private static Expr Decreases(ImmutableArray<Expr> next, ImmutableArray<Expr> current)
        {
            var result = next.Length > current.Length ? Expr.True : Expr.False;
            for (int i = Math.Min(next.Length, current.Length) - 1; i >= 0; i--)
                result = Expr.Or(Expr.And(next[i] < current[i], Expr.Int(0) <= current[i]), Expr.And(Expr.Equal(next[i], current[i]), result));

            return result;
        }

        private void CheckTermination(BoundExpression node, EffectiveContract contract, Expr heap, Expr? instance, ImmutableArray<Expr> arguments, Context context)
        {
            // A class invariant or a subset type has no contract of its own and no recursion group: only the callee is checked.
            if (_contract is { HasDecreasesStar: true })
                return;

            if (contract.HasDecreasesStar)
                Check(Expr.False, VerificationDiagnostic.TerminationMightFail, node, context, $"'{contract.Method}' is declared 'decreases *'");
            else if (_group.Contains(contract.Method.OriginalDefinition) && !IsCallToItself(contract.Method, instance, arguments))
                Check(Decreases(GetMeasure(contract, heap, instance, arguments), _measure), VerificationDiagnostic.TerminationMightFail, node, context, "the measure might not decrease at this recursive call");
        }

        /// <summary>In the postcondition of a function, the same call is another name of the result.</summary>
        private bool IsCallToItself(MethodSymbol method, Expr? instance, ImmutableArray<Expr> arguments)
            => _isPostcondition && method.OriginalDefinition == (object)_method && Equals(instance, CurrentScope.This) && arguments.SequenceEqual(EntryArguments);

        #endregion

        #region Frames

        /// <summary>What can be written since a point of the execution.</summary>
        /// <param name="Heap">The state at this point: the objects that are allocated later can be written freely.</param>
        private sealed record Frame(Expr Heap, ImmutableArray<Expr> Items);

        private ImmutableList<Frame> _frames = [];

        /// <summary>The collections that a <c>foreach</c> is reading.</summary>
        private ImmutableList<Expr> _iterated = [];

        /// <summary>The objects that the member can write, as objects and as sets of objects.</summary>
        private ImmutableArray<Expr> GetFrame()
            => _method.MethodKind == MethodKind.StaticConstructor
                ? [_logic.GetStaticObject(_method.ContainingType)]
                : GetModifies(_contract, s_oldHeap, CurrentScope.This, EntryArguments);

        private ImmutableArray<Expr> GetModifies(EffectiveContract contract, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
            => contract.Modifies.SelectAsArray(c => _logic.GetFrameItem(heap, _logic.Translate(c.Content, _logic.CreateScope(c.Origin, heap, heap, instance, arguments)), c.Content.Type));

        private void CheckWrite(BoundNode node, Expr reference)
            => CheckFrameItem(reference, VerificationDiagnostic.ModifiesViolation, node);

        private void CheckFrameItem(Expr item, VerificationDiagnostic diagnostic, BoundNode node)
        {
            foreach (var collection in _iterated)
                CheckFrameItem(item, r => Expr.Not(Expr.Equal(Logic.GetObject(r), collection)), VerificationDiagnostic.CollectionModifiedDuringIteration, node, CurrentContext);

            foreach (var frame in _frames)
                CheckFrameItem(item, r => Expr.Or(Expr.Not(Logic.IsAllocated(frame.Heap, Logic.GetObject(r))), Logic.IsIn(r, frame.Items)), diagnostic, node, CurrentContext);
        }

        /// <param name="item">An object, a set of objects, or a span.</param>
        private void CheckFrameItem(Expr item, Func<Expr, Expr> condition, VerificationDiagnostic diagnostic, BoundNode node, Context context)
        {
            if (item.Sort == Logic.Ref)
            {
                // Nothing can be written or read through null.
                Check(Expr.Or(Expr.Equal(item, Logic.Null), condition(item)), diagnostic, node, context);
                return;
            }

            if (item.Sort == Logic.Span)
            {
                Check(Expr.Or(Expr.Equal(Logic.SpanLength(item), Expr.Int(0)), condition(item)), diagnostic, node, context);
                return;
            }

            var reference = _logic.CreateBoundVariable("r", Logic.Ref);
            var isIn = Logic.IsIn(reference, item);
            var isObject = Expr.And(Expr.Not(Expr.Equal(reference, Logic.Null)), isIn);
            Check(condition(reference), diagnostic, node, context.Bind([reference], isObject));

            // A quantified obligation is not assumed afterwards, because it has no trigger. The next calls need this one.
            if (!context.HasVariables)
                Assume(context.Close(Expr.ForAll([reference], Expr.Implies(isObject, condition(reference)), [isIn])));
        }

        /// <summary>Forgets what a piece of code can have changed since <paramref name="before"/>.</summary>
        /// <param name="constructed">The object whose constructor has run: its read-only fields can have changed too.</param>
        private void ChangeHeap(Expr before, ImmutableArray<Expr> items, Expr? constructed)
        {
            Emit(new Havoc(s_heap));
            Assume(Logic.IsGood(s_heap));
            Assume(Unchanged(before, constructed is null ? items : items.Add(constructed), constructed));
            Assume(StillAllocated(before));
        }

        /// <summary>The objects that were allocated and that are not in the frame have kept their state.</summary>
        /// <param name="start">The state where the frame begins, when it is older than <paramref name="before"/>: the objects that are newer can have changed.</param>
        private Expr Unchanged(Expr before, ImmutableArray<Expr> items, Expr? constructed = null, Expr? start = null)
        {
            var reference = _logic.CreateBoundVariable("r", Logic.Ref);
            var field = _logic.CreateBoundVariable("f", Logic.Field);
            var current = Logic.ReadBox(s_heap, reference, field);
            var isReadOnly = Expr.Apply("field.id", Sort.Int, field) < Expr.Int(0);
            if (constructed is not null)
                isReadOnly = Expr.And(isReadOnly, Expr.Not(Expr.Equal(reference, constructed)));

            var isWritable = items.IsEmpty ? Expr.False : Expr.And(Logic.IsIn(reference, field, items), Expr.Not(isReadOnly));
            return Expr.ForAll(
                [reference, field],
                Expr.Implies(Expr.And(Logic.IsAllocated(start ?? before, reference), Expr.Not(isWritable)), Expr.Equal(current, Logic.ReadBox(before, reference, field))),
                [current]);
        }

        /// <summary>
        /// The code that runs during an "await" is unknown, and it can write every object that it reaches. Only the read-only fields
        /// keep their value.
        /// </summary>
        private void Suspend()
        {
            var before = Snapshot(s_heap, "heap");
            Emit(new Havoc(s_heap));
            Assume(Logic.IsGood(s_heap));
            Assume(ReadOnlyUnchanged(before));
            Assume(StillAllocated(before));
        }

        private Expr ReadOnlyUnchanged(Expr before)
        {
            var reference = _logic.CreateBoundVariable("r", Logic.Ref);
            var field = _logic.CreateBoundVariable("f", Logic.Field);
            var current = Logic.ReadBox(s_heap, reference, field);
            return Expr.ForAll(
                [reference, field],
                Expr.Implies(Expr.And(Logic.IsAllocated(before, reference), Expr.Apply("field.id", Sort.Int, field) < Expr.Int(0)), Expr.Equal(current, Logic.ReadBox(before, reference, field))),
                [current]);
        }

        private Expr StillAllocated(Expr before)
        {
            var reference = _logic.CreateBoundVariable("r", Logic.Ref);
            var isAllocated = Logic.IsAllocated(s_heap, reference);
            var wasAllocated = Logic.IsAllocated(before, reference);
            return Expr.ForAll([reference], Expr.Implies(wasAllocated, isAllocated), [isAllocated], [wasAllocated]);
        }

        #endregion

        #region Calls with effects

        /// <summary>Replaces a call by its contract: what it requires is checked, and what it ensures is the only thing that is known of it.</summary>
        /// <param name="beforeAllocation">The state before the allocation of the object, for a constructor called by <c>new</c>.</param>
        /// <param name="targets">The variables given by reference, at the position of their parameter.</param>
        private Expr? EmitCall(
            BoundExpression node, MethodSymbol method, Expr? instance, ImmutableArray<Expr> arguments, ImmutableArray<BoundExpression> nodes, ImmutableArray<Target?> targets, Expr? beforeAllocation = null)
        {
            bool isConstructor = method.MethodKind == MethodKind.Constructor;
            bool isAwaited = _awaited.Contains(node);
            if (_contracts.IsTaskMethod(method) && !isAwaited)
                throw Logic.Unsupported(node, "a task that is not awaited where it is created");

            bool isIterator = _contracts.IsIteratorMethod(method);
            if (isIterator && !_enumerated.Contains(node))
                throw Logic.Unsupported(node, "an iterator that is not the collection of a 'foreach' statement");

            var resultType = _contracts.GetResultType(method);
            var resultSort = resultType.HasType ? _logic.GetSort(resultType.Type, node.Syntax) : null;
            if (!RequireContract(node, method))
                return resultSort is null ? null : CreateTemporary("unknown", resultSort);

            var contract = _contracts.GetEffectiveContract(method);
            if (isIterator && GetIteratorLimit(contract) is { } limit)
                throw Logic.Unsupported(node, limit);

            CheckCall(node, contract, instance, arguments, nodes, CurrentScope, CurrentContext);
            if (_isConstructor && !(isConstructor && Equals(instance, CurrentScope.This)) && (Equals(instance, CurrentScope.This) || arguments.Contains(CurrentScope.This!)))
                CheckInitialized(node.Syntax.Location);

            // The contract speaks of the values at the time of the call.
            instance = instance is null ? null : Snapshot(instance, "receiver");
            arguments = arguments.SelectAsArray(a => Snapshot(a, "argument"));
            var items = GetModifies(contract, s_heap, instance, arguments).SelectAsArray(i => Snapshot(i, "frame"));
            foreach (var item in items)
                CheckFrameItem(item, VerificationDiagnostic.ModifiesViolation, node);

            // A call that writes nothing and returns no object leaves nothing that the caller could observe.
            Expr before = s_heap;
            if (isAwaited || isIterator)
            {
                before = Snapshot(s_heap, "heap");
                Suspend();
            }
            else if (!items.IsEmpty || isConstructor || resultType.HasType && ContainsReference(resultType.Type) || !contract.Throws.IsEmpty || targets.Any(t => t is not null))
            {
                before = Snapshot(s_heap, "heap");
                ChangeHeap(before, items, isConstructor ? instance : null);
                KeepInitialized(before);
            }

            var oldArguments = arguments;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] is { } target)
                {
                    var parameter = method.Parameters[i];
                    var value = CreateTemporary(parameter.Name, arguments[i].Sort);
                    Emit(new Havoc(value));
                    Assume(_logic.GetFacts(value, ContractManager.GetOutputType(parameter), s_heap, _isGhost));
                    Write(target, value, node);
                    arguments = arguments.SetItem(i, value);
                }
            }

            var old = beforeAllocation ?? before;
            foreach (var clause in contract.Throws)
            {
                var origin = _block;
                MoveTo(CreateBlock("throws"));
                var exception = CreateTemporary("exception", Logic.Ref);
                Emit(new Havoc(exception));
                Assume(Expr.And(_logic.IsInstance(exception, clause.Content.Exception), Logic.IsAllocated(s_heap, exception)));
                if (!isConstructor)
                {
                    foreach (var invariant in _logic.GetEnsuredInvariants(method, s_heap, old, instance, arguments, result: null))
                        Assume(invariant);
                }

                if (clause.Content.Condition is { } condition)
                    Assume(_logic.Translate(condition, _logic.CreateScope(clause.Origin, s_heap, old, instance, arguments, result: null, oldArguments)));

                if (isAwaited)
                    Suspend();

                Throw(exception, clause.Content.Exception, node);
                _block = origin;
            }

            if (!contract.Throws.IsEmpty)
                MoveTo(CreateBlock("returns"));

            Variable? result = null;
            if (resultSort is not null)
            {
                result = CreateTemporary("result", resultSort);
                Emit(new Havoc(result));
                Assume(_logic.GetFacts(result, resultType, s_heap));
                if (_contracts.GetSubsetType(method) is { } subset)
                    Assume(_logic.GetSubsetCondition(subset, result));
            }

            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] is not null)
                    Assume(GetConditionalNotNull(method.Parameters[i], arguments[i], result));
            }

            foreach (var invariant in _logic.GetEnsuredInvariants(method, s_heap, old, instance, arguments, result))
                Assume(invariant);

            foreach (var clause in contract.Ensures)
                Assume(_logic.Translate(clause.Content, _logic.CreateScope(clause.Origin, s_heap, old, instance, arguments, result, oldArguments) with { Revealed = CurrentScope.Revealed }));

            if (isConstructor)
                AssumeConstructed(method, instance!);

            // Other code can run between the end of the task and the rest of the member.
            if (isAwaited)
                Suspend();

            // The postconditions speak of the end of the iteration, which has not begun.
            if (isIterator)
                Assign(s_heap, before);

            return result;
        }

        /// <summary>The calls of iterators that are the collection of a "foreach".</summary>
        private readonly HashSet<BoundExpression> _enumerated = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The caller knows the whole sequence from the start: the iterator would give the rest of it, whatever the loop does. An
        /// exception or an infinite iteration would make this wrong.
        /// </summary>
        private static string? GetIteratorLimit(EffectiveContract contract)
            => !contract.Throws.IsEmpty || !contract.Modifies.IsEmpty || contract.HasDecreasesStar
                ? "an iterator with a 'throws', a 'modifies' or a 'decreases *' clause" : null;

        /// <summary>Runs an iterator until its next element: it can only write the objects that are newer than its call.</summary>
        private void Advance(Expr call)
        {
            var before = Snapshot(s_heap, "heap");
            Emit(new Havoc(s_heap));
            Assume(Logic.IsGood(s_heap));
            Assume(Unchanged(before, [], start: call));
            Assume(ReadOnlyUnchanged(before));
            Assume(StillAllocated(before));
        }

        /// <summary>Gives an element to the caller of the iterator, whose code then runs until it asks for the next one.</summary>
        private void VisitYield(BoundYieldReturnStatement node)
        {
            if (!_handlers.IsEmpty)
                throw Logic.Unsupported(node, "a 'yield return' in a 'try' statement");

            if (!_iterated.IsEmpty)
                throw Logic.Unsupported(node, "a 'yield return' in a 'foreach' statement over a collection that other code can change");

            var value = Evaluate(node.Expression);
            CheckValue(node.Expression, value, ContractManager.GetElementType(_method), subset: null, CurrentScope, CurrentContext);
            CheckOwned(node.Expression, value, container: null);
            var result = GetResult()!;
            Assign(result, Logic.SequenceAppend(result, Track(node.Expression, value)));
            Suspend();
        }

        /// <summary>The calls that are the operand of an "await".</summary>
        private readonly HashSet<BoundExpression> _awaited = new(ReferenceEqualityComparer.Instance);

        private Expr EvaluateAwait(BoundAwaitExpression node)
        {
            var operand = node.Expression;
            if (operand is BoundCall { Method: { Name: "ConfigureAwait", MethodKind: MethodKind.Ordinary, ContainingType: var type }, ReceiverOpt: { } receiver, Arguments: [{ ConstantValueOpt: not null }] } && _contracts.IsTask(type))
                operand = receiver;

            if (operand is not BoundCall call || !_contracts.IsTaskMethod(call.Method))
                throw Logic.Unsupported(node, "an 'await' whose operand is not a call that returns a task");

            if (!_iterated.IsEmpty)
                throw Logic.Unsupported(node, "an 'await' in a 'foreach' statement over a collection that other code can change");

            // The other code sees the objects of the member.
            foreach (var invariant in _logic.GetRequiredInvariants(_method, s_heap, CurrentScope.This, ExitArguments))
                Check(invariant, VerificationDiagnostic.InvariantMightNotHoldAtCall, node, CurrentContext, _method.ContainingType);

            _awaited.Add(call);
            return Evaluate(call);
        }

        /// <summary>Finds the points where other code runs: "await" and "yield return".</summary>
        private sealed class AwaitFinder : ContractTreeWalker
        {
            private bool _isFound;

            internal static bool Find(BoundNode node)
            {
                var finder = new AwaitFinder();
                finder.Visit(node);
                return finder._isFound;
            }

            public override BoundNode? VisitYieldReturnStatement(BoundYieldReturnStatement node)
            {
                _isFound = true;
                return null;
            }

            public override BoundNode? VisitAwaitExpression(BoundAwaitExpression node)
            {
                _isFound = true;
                return null;
            }
        }

        /// <summary>A call of a local function whose body is being translated.</summary>
        /// <param name="Handlers">The <c>try</c> statements around the call.</param>
        private sealed record LocalCall(MethodSymbol Function, Variable? Result, Block End, ImmutableStack<Handler> Handlers);

        private ImmutableStack<LocalCall> _calls = [];
        private int _localCallCount;
        private Dictionary<MethodSymbol, BoundBlock>? _localBodies;

        // ponytail: two calls in each function of a chain double the work; a cache of the translation if a real program reaches the limit.
        private const int MaxLocalCalls = 256;

        /// <summary>The parameters of the member and of the local functions that contain the current statement.</summary>
        private IEnumerable<ParameterSymbol> VisibleParameters => _method.Parameters.Concat(_calls.SelectMany(c => c.Function.Parameters));

        /// <summary>
        /// Replaces the call by the body of the function, which has no contract: what it captures is the current state, and what it
        /// does is known exactly.
        /// </summary>
        private Expr EvaluateLocalCall(BoundExpression node, MethodSymbol callee, ImmutableArray<Expr> arguments, ImmutableArray<BoundExpression> nodes)
        {
            var function = callee.OriginalDefinition;
            _localBodies ??= LocalFunctionCollector.Collect(_body!);
            var reason = function.IsAsync ? "an asynchronous local function"
                : function.IsIterator ? "a local function that is an iterator"
                : function.IsGenericMethod ? "a generic local function"
                : function.RefKind != RefKind.None || function.Parameters.Any(p => p.RefKind != RefKind.None) ? "a local function with a reference in its signature"
                : _calls.Any(c => c.Function == (object)function) ? "a recursive local function"
                : !_localBodies.ContainsKey(function) ? "a local function without body"
                : ++_localCallCount > MaxLocalCalls ? $"more than {MaxLocalCalls} calls of local functions, with the ones that they contain,"
                : null;
            if (reason is not null)
                throw Logic.Unsupported(node, reason);

            var scope = CurrentScope;
            for (int i = 0; i < arguments.Length; i++)
            {
                var parameter = function.Parameters[i];
                CheckArgument(nodes[i], arguments[i], parameter, function, CurrentContext);

                // The function can assign its parameter, and "old" is the value that it has received.
                var value = new Variable($"{parameter.Name}#call{++_lastTemporary}", arguments[i].Sort);
                var old = CreateTemporary("old." + parameter.Name, value.Sort);
                Emit(new Assign(value, arguments[i]));
                Emit(new Assign(old, value));
                scope = scope with { Variables = scope.Variables.SetItem(parameter, value), OldVariables = scope.OldVariables.SetItem(parameter, old) };
            }

            var outer = CurrentScope;
            var locals = _locals;
            var result = function.ReturnsVoid ? null : CreateTemporary("result", _logic.GetSort(function.ReturnType, node.Syntax));
            var end = CreateBlock("return");
            CurrentScope = scope;
            _calls = _calls.Push(new LocalCall(function, result, end, _handlers));
            VisitCopy(_localBodies[function]);
            _calls = _calls.Pop();
            CurrentScope = outer;
            _locals = locals;
            MoveTo(end);
            return result ?? Expr.True;
        }

        private void ReturnFromLocal(BoundExpression? value, LocalCall call)
        {
            if (value is not null)
            {
                var returned = Evaluate(value);
                if (call.Result is not null)
                {
                    CheckValue(value, returned, call.Function.ReturnTypeWithAnnotations, _contracts.GetSubsetType(call.Function), CurrentScope, CurrentContext);
                    Assign(call.Result, returned);
                }
            }

            RunFinally(call.Handlers);
            _block.Successors.Add(call.End);
            EndPath();
        }

        private sealed class LocalFunctionCollector : ContractTreeWalker
        {
            private readonly Dictionary<MethodSymbol, BoundBlock> _bodies = new(ReferenceEqualityComparer.Instance);

            internal static Dictionary<MethodSymbol, BoundBlock> Collect(BoundNode node)
            {
                var collector = new LocalFunctionCollector();
                collector.Visit(node);
                return collector._bodies;
            }

            public override BoundNode? VisitLocalFunctionStatement(BoundLocalFunctionStatement node)
            {
                if ((node.BlockBody ?? node.ExpressionBody) is { } body)
                    _bodies.Add(node.Symbol, body);

                return base.VisitLocalFunctionStatement(node);
            }
        }

        private bool ContainsReference(TypeSymbol type)
            => Logic.IsReference(type) && !_contracts.IsDatatype(type)
                || Logic.IsSpan(type)
                || type is NamedTypeSymbol named && named.TypeArgumentsWithAnnotationsNoUseSiteDiagnostics.Any(t => ContainsReference(t.Type))
                || type.IsTupleType && ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations.Any(t => ContainsReference(t.Type));

        #endregion

        #region Constructors

        /// <summary>The state of the object at the beginning of its constructor: it is new, and its fields have their default value.</summary>
        private void AssumeNewObject(Expr instance)
        {
            Assume(Expr.And(Expr.Not(Expr.Equal(instance, Logic.Null)), Expr.Not(Logic.IsAllocated(s_heap, instance)), _logic.IsInstance(instance, _method.ContainingType)));
            Assume(Expr.Equal(instance, _logic.Constructing));
            foreach (var field in GetFields(_method.ContainingType))
                Assume(Expr.Equal(_logic.ReadField(s_heap, instance, field, field.Type), _logic.GetDefaultValue(field.Type)));

            Assign(s_heap, Expr.Apply("heap.allocate", Logic.Heap, s_heap, instance));
            Assume(Logic.IsGood(s_heap));
        }

        private static IEnumerable<FieldSymbol> GetFields(NamedTypeSymbol type)
            => type.GetMembers().OfType<FieldSymbol>().Where(f => !f.IsStatic);

        /// <summary>The fields that a constructor must initialize, with the condition that their value must satisfy.</summary>
        private IEnumerable<(FieldSymbol Field, VerificationDiagnostic Diagnostic, Expr Condition)> GetInitializedFields(Expr heap, NamedTypeSymbol type, Expr instance)
        {
            foreach (var field in GetFields(type))
            {
                if (_contracts.IsDeclaredGhost(field))
                    continue;

                var value = _logic.ReadField(heap, instance, field, field.Type);
                if (Logic.IsNonNullable(field.TypeWithAnnotations) && _logic.GetExcluded(field.Type) is { } none)
                    yield return (field, VerificationDiagnostic.NonNullFieldNotInitialized, Expr.Not(Expr.Equal(value, none)));

                if (_logic.GetSubsetType(field) is { } subset)
                    yield return (field, VerificationDiagnostic.SubsetConstraintViolation, _logic.GetSubsetCondition(subset, value));
            }
        }

        private void CheckInitialized(Location location)
        {
            foreach (var (field, diagnostic, condition) in GetInitializedFields(s_heap, _method.ContainingType, CurrentScope.This!))
                Check(condition, diagnostic, location, CurrentContext, related: field.GetFirstLocationOrNone(), field.AssociatedSymbol ?? field);
        }

        /// <summary>No code can put a field back in its initial state.</summary>
        private void KeepInitialized(Expr before)
        {
            if (!_isConstructor)
                return;

            for (var type = _method.ContainingType; type is not null && type.DeclaringCompilation is not null; type = type.BaseTypeNoUseSiteDiagnostics)
            {
                foreach (var (was, isNow) in GetInitializedFields(before, type, CurrentScope.This!).Zip(GetInitializedFields(s_heap, type, CurrentScope.This!), (b, a) => (b, a)))
                    Assume(Expr.Implies(was.Condition, isNow.Condition));
            }
        }

        /// <summary>What every constructor guarantees.</summary>
        private void AssumeConstructed(MethodSymbol constructor, Expr instance)
        {
            if (constructor.ContainingType.DeclaringCompilation is null)
                return;

            if (_isConstructor && _contracts.IsVerified(constructor))
            {
                for (var type = constructor.ContainingType; type is not null && type.DeclaringCompilation is not null; type = type.BaseTypeNoUseSiteDiagnostics)
                {
                    foreach (var (_, _, condition) in GetInitializedFields(s_heap, type, instance))
                        Assume(condition);
                }
            }

            // The constructor that the compiler writes only runs the initializers.
            if (constructor.IsImplicitlyDeclared && constructor.ParameterCount == 0)
            {
                foreach (var field in GetFields(constructor.ContainingType))
                {
                    if ((field.AssociatedSymbol ?? field).DeclaringSyntaxReferences.All(r => r.GetSyntax() is VariableDeclaratorSyntax { Initializer: null } or PropertyDeclarationSyntax { Initializer: null }))
                        Assume(Expr.Equal(_logic.ReadField(s_heap, instance, field, field.Type), _logic.GetDefaultValue(field.Type)));
                }
            }
        }

        #endregion

        #region Inheritance

        /// <summary>An override can replace the member that it overrides: it accepts at least the same calls, and it writes nothing more.</summary>
        private void TranslateOverride()
        {
            if (_contract.BaseMethods.IsEmpty)
                return;

            var own = _contract.Own;
            foreach (var parent in _contract.BaseMethods)
            {
                var contract = _contracts.GetEffectiveContract(parent);
                foreach (var clause in own.Throws)
                {
                    var discarded = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
                    if (!contract.Throws.Any(t => clause.Exception.IsEqualToOrDerivedFrom(t.Content.Exception, TypeCompareKind.AllIgnoreOptions, ref discarded)))
                        Reject(VerificationDiagnostic.UndeclaredException, clause.Syntax.Location, clause.Exception);
                }

                StartProcedure($"override of {parent}");
                AssumeEntry(_logic.GetRequiredInvariants(parent, s_heap, CurrentScope.This, _method.Parameters.SelectAsArray(p => (Expr)_logic.GetParameter(p))));
                foreach (var invariant in _logic.GetRequiredInvariants(_method, s_heap, CurrentScope.This, EntryArguments))
                    Check(invariant, VerificationDiagnostic.OverridePreconditionTooStrong, MemberLocation, CurrentContext, related: null, parent);

                foreach (var clause in contract.Requires)
                    Assume(_logic.Translate(clause.Content.Condition, CreateEntryScope(clause.Origin)));

                foreach (var clause in own.Requires)
                    Check(_logic.Translate(clause.Condition, CreateEntryScope(_method)), VerificationDiagnostic.OverridePreconditionTooStrong, clause.Condition, CurrentContext, parent);

                var modifies = GetModifies(contract, s_oldHeap, CurrentScope.This, EntryArguments);
                foreach (var clause in own.Modifies)
                    CheckFrameItem(_logic.Translate(clause, CreateEntryScope(_method)), r => Logic.IsIn(r, modifies), VerificationDiagnostic.ModifiesViolation, clause, CurrentContext);

                var reads = _logic.GetReads(contract, s_oldHeap, CurrentScope.This, EntryArguments);
                foreach (var clause in own.Reads)
                    CheckFrameItem(_logic.Translate(clause, CreateEntryScope(_method)), r => Logic.IsIn(r, reads), VerificationDiagnostic.ReadsViolation, clause, CurrentContext);
            }
        }

        #endregion
    }
}
