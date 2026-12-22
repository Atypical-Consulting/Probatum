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
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>What must be proven, and what to report when the proof fails.</summary>
    internal sealed record ProofObligation(VerificationDiagnostic Diagnostic, Location Location, Location? Related, ImmutableArray<object> Arguments);

    /// <summary>
    /// Translates a member to the intermediate language: one procedure for the good formation of its contract, and one for its
    /// body. Everything that can go wrong at run time becomes an assertion.
    /// </summary>
    internal sealed partial class MemberVerifier
    {
        private static readonly Variable s_heap = new(".heap", Logic.Heap);
        private static readonly Variable s_oldHeap = new(".old.heap", Logic.Heap);
        private static readonly Variable s_this = new(".this", Logic.Ref);

        private readonly ContractManager _contracts;
        private readonly MethodSymbol _method;
        private readonly EffectiveContract _contract;
        private readonly Logic _logic;
        private readonly ImmutableHashSet<MethodSymbol> _group;
        private readonly bool _isConstructor;
        private readonly ImmutableArray<SyntaxNode> _declarations;

        /// <summary>The code can only read its frame.</summary>
        private bool _isPure;

        private readonly List<ProofObligation> _obligations = [];
        private readonly List<ProofObligation> _errors = [];

        private Procedure _procedure = new("");
        private Block _block = new("");
        private Scope _scope;
        private int _lastTemporary;

        /// <summary>The code being translated is erased: its arithmetic is the one of the mathematics.</summary>
        private bool _isGhost;

        private Scope CurrentScope
        {
            get => _scope with { IsCompiled = !_isGhost };

            [MemberNotNull(nameof(_scope))]
            set => _scope = value;
        }

        /// <summary>The scope of the clauses that are written in the body: they are mathematics, even when the body runs.</summary>
        private Scope ClauseScope => _scope with { IsCompiled = false };

        /// <summary>The local variables in scope, whose values explain a failure.</summary>
        private ImmutableList<LocalSymbol> _locals = [];

        private MemberVerifier(ContractManager contracts, MethodSymbol method)
        {
            _contracts = contracts;
            _method = method;
            _declarations = method.DeclaringSyntaxReferences.SelectAsArray(r => r.GetSyntax());
            _contract = contracts.GetEffectiveContract(method);

            // Even without recursion, the member must not be used to prove itself.
            _group = contracts.GetRecursionGroup(method).Add(method.OriginalDefinition);
            _isConstructor = method.MethodKind == MethodKind.Constructor;
            _logic = new Logic(contracts, method.ToDisplayString()) { VerifiedGroup = _group, HasConstructing = _isConstructor };
            _isPure = contracts.IsPure(method);
            CurrentScope = new Scope { Heap = s_heap, OldHeap = s_oldHeap };
        }

        internal IvlProgram Program => _logic.Program;

        /// <summary>The obligations, whose index is the identifier of the assertions of the program.</summary>
        internal IReadOnlyList<ProofObligation> Obligations => _obligations;

        /// <summary>The errors that need no proof. They prevent the verification of the member.</summary>
        internal IReadOnlyList<ProofObligation> Errors => _errors;

        /// <summary>The quantifiers of the member that have no trigger.</summary>
        internal IEnumerable<SyntaxNode> QuantifiersWithoutTrigger => _logic.QuantifiersWithoutTrigger.Distinct().Where(q => _declarations.Any(d => d.SyntaxTree == q.SyntaxTree && d.FullSpan.Contains(q.FullSpan)));

        /// <param name="body">The body, or null for a member that only has a contract.</param>
        /// <param name="isTracking">Gives a name to the values of the code (<see cref="TrackedValues"/>).</param>
        internal static MemberVerifier Translate(ContractManager contracts, MethodSymbol method, BoundBlock? body, ImmutableArray<BoundInitializer> initializers, bool isTracking = false)
        {
            var verifier = new MemberVerifier(contracts, method) { _isTracking = isTracking };
            verifier.Translate(() =>
            {
                verifier.CheckSignature(hasBody: body is not null);
                verifier.TranslateContract();
                verifier.TranslateOverride();
                if (body is not null)
                    verifier.TranslateBody(body, initializers);
            });
            return verifier;
        }

        private void Translate(Action translate)
        {
            try
            {
                translate();
                _logic.Complete();
            }
            catch (UnsupportedConstructException e)
            {
                // The contract of a reference has no position in the sources.
                var location = e.Syntax is { } syntax && _contracts.IsSource(syntax) ? syntax.Location : MemberLocation;
                Reject(VerificationDiagnostic.NotSupportedInVerifiedCode, location, e.Message);
            }
        }

        private Location MemberLocation => _method?.GetFirstLocationOrNone() ?? _declarations[0].Location;

        private object MemberName => _method.AssociatedSymbol ?? _method;

        private void Reject(VerificationDiagnostic diagnostic, Location location, params object[] arguments)
            => _errors.Add(new ProofObligation(diagnostic, location, Related: null, [.. arguments]));

        /// <summary>The constructs that are visible in the signature are reported once, and the body is not analyzed.</summary>
        private void CheckSignature(bool hasBody)
        {
            bool isTask = _contracts.IsTaskMethod(_method);
            bool isIterator = _contracts.IsIteratorMethod(_method);
            var reason = _method.IsIterator && (!isIterator || _isPure || _contracts.IsGhost(_method) || _method.MethodKind is not (MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation))
                    ? "an iterator that is pure or ghost, or that is not a method that returns an 'IEnumerable<T>',"
                : isIterator && GetIteratorLimit(_contract) is { } limit ? limit
                : _contract.BaseMethods.Any(m => _contracts.IsIteratorMethod(m) != isIterator) ? "an iterator that replaces another kind of method, or the contrary"
                : _method.IsAsync && !isTask ? "an asynchronous method that is pure, or that does not return a task,"
                : !_method.IsAsync && isTask && hasBody ? "a method that returns a task and is not 'async'"
                : _contract.BaseMethods.Any(m => _contracts.IsTaskMethod(m) != isTask) ? "a task that replaces the result of another type"
                : _method.RefKind != RefKind.None ? "a method that returns a reference"
                : _method.IsVararg ? "a method with a variable number of arguments"
                : null;
            if (reason is not null)
                throw new UnsupportedConstructException(null, reason);

            foreach (var type in _method.Parameters.Select(p => p.Type).Concat(_contracts.GetResultType(_method) is { HasType: true } result ? [result.Type] : []))
            {
                // The type of a delegate without contract is accepted: it can be stored, but not called.
                if (type.ContainsDynamic())
                    throw new UnsupportedConstructException(null, "the type 'dynamic'");

                _logic.GetSort(type);
            }
        }

        #region Blocks

        private int _lastBlock;

        private Block CreateBlock(string name = "block") => new($"{name}.{++_lastBlock}");

        /// <summary>Continues in a block, after the current one.</summary>
        private void MoveTo(Block block)
        {
            _block.Successors.Add(block);
            StartBlock(block);
        }

        private void StartBlock(Block block)
        {
            _block = block;
            _procedure.Blocks.Add(block);
        }

        /// <summary>What follows cannot be reached.</summary>
        private void EndPath() => _block = CreateBlock("unreachable");

        private void StartProcedure(string name)
        {
            _procedure = new Procedure(name);
            Program.Procedures.Add(_procedure);
            StartBlock(CreateBlock("entry"));
        }

        /// <summary>Translates a part of a proof that has no influence on what follows.</summary>
        private void InBranch(Action translate)
        {
            var origin = _block;
            MoveTo(CreateBlock("proof"));
            translate();
            _block = origin;
            MoveTo(CreateBlock());
        }

        private void Emit(Statement statement) => _block.Statements.Add(statement);

        private void Assume(Expr condition)
        {
            if (condition != Expr.True)
                Emit(new Assume(condition));
        }

        private void Assign(Variable target, Expr value)
        {
            if (!target.Equals(value))
                Emit(new Assign(target, value));
        }

        private Variable CreateTemporary(string name, Sort sort) => new($".{name}.{++_lastTemporary}", sort);

        /// <summary>Keeps the current value of an expression.</summary>
        private Expr Snapshot(Expr value, string name = "value")
        {
            if (!value.DescendantsAndSelf().OfType<Variable>().Any() || value is Variable { Name: ['.', ..] } variable && !variable.Equals(s_heap))
                return value;

            var temporary = CreateTemporary(name, value.Sort);
            Emit(new Assign(temporary, value));
            return temporary;
        }

        #endregion

        #region Obligations

        /// <summary>The conditions under which an expression is evaluated, inside of the current statement.</summary>
        private sealed record Context(bool IsGhost)
        {
            public ImmutableArray<(ImmutableArray<Variable> Variables, Expr Hypothesis)> Layers { get; init; } = [];

            /// <summary>The expression is the body of a lambda.</summary>
            public bool IsLambda { get; init; }

            /// <summary>The bound variables would make a quantifier of the assertion.</summary>
            public bool HasVariables => Layers.Any(l => !l.Variables.IsEmpty);

            public Context Assume(Expr hypothesis) => hypothesis == Expr.True ? this : this with { Layers = Layers.Add(([], hypothesis)) };

            public Context Bind(ImmutableArray<Variable> variables, Expr guard) => this with { Layers = Layers.Add((variables, guard)) };

            public Expr Close(Expr condition, bool hasTrigger = false)
            {
                for (int i = Layers.Length - 1; i >= 0; i--)
                {
                    var (variables, hypothesis) = Layers[i];
                    condition = Expr.Implies(hypothesis, condition);
                    if (!variables.IsEmpty)
                        condition = Expr.ForAll(variables, condition, hasTrigger ? TriggerFinder.Find(variables, condition) : []);
                }

                return condition;
            }
        }

        private Context CurrentContext => new(_isGhost);

        private int CreateObligation(VerificationDiagnostic diagnostic, Location location, Location? related, object[] arguments)
        {
            _obligations.Add(new ProofObligation(diagnostic, location, related, [.. arguments]));
            return _obligations.Count - 1;
        }

        private void Check(Expr condition, VerificationDiagnostic diagnostic, Location location, Context context, Location? related, params object[] arguments)
        {
            if (context.IsLambda && diagnostic != VerificationDiagnostic.LambdaNotPure)
            {
                arguments = [string.Format(diagnostic.GetDescriptor().MessageFormat.ToString(), arguments)];
                diagnostic = VerificationDiagnostic.LambdaNotPure;
            }

            // Each part of a conjunction is a simpler question.
            foreach (var part in condition is Application { Function: "and" } and ? and.Arguments : [condition])
            {
                var goal = context.Close(part);
                if (goal != Expr.True)
                    Emit(new Assert(goal, CreateObligation(diagnostic, location, related, arguments), GetVisibleValues()) { IsAssumed = !context.HasVariables });
            }
        }

        private void Check(Expr condition, VerificationDiagnostic diagnostic, BoundNode node, Context context, params object[] arguments)
            => Check(condition, diagnostic, node.Syntax.Location, context, related: null, arguments);

        /// <summary>The variables of the source whose value is given with a failure.</summary>
        private ImmutableArray<(string, Expr)> GetVisibleValues()
        {
            var result = ImmutableArray.CreateBuilder<(string, Expr)>();
            foreach (var parameter in _method?.Parameters ?? [])
            {
                if (CurrentScope.Variables.TryGetValue(parameter, out var value))
                    Add(parameter.Name, parameter.Type, value);
            }

            foreach (var local in _locals)
                Add(local.Name, local.Type, CurrentScope.Variables.TryGetValue(local, out var value) ? value : _logic.GetLocal(local, CurrentScope));

            return result.ToImmutable();

            void Add(string name, TypeSymbol type, Expr value)
            {
                if (value.Sort == Sort.Int || value.Sort == Sort.Real || value.Sort == Sort.Bool)
                    result.Add((name, value));
                else if (type is ArrayTypeSymbol)
                    result.Add((name + ".Length", Logic.ArrayLength(value)));
                else if (type.SpecialType == SpecialType.System_String)
                    result.Add((name + ".Length", Logic.StringLength(value)));
            }
        }

        #endregion

        #region Contract

        /// <summary>The state at the entry of the member: its preconditions and its types are the only things that are known.</summary>
        private void AssumeEntry(IEnumerable<Expr>? invariants = null)
        {
            Assume(Logic.IsGood(s_heap));
            Assign(s_oldHeap, s_heap);
            CurrentScope = new Scope { Heap = s_heap, OldHeap = s_oldHeap };
            if (!_method.IsStatic)
            {
                var type = TypeWithAnnotations.Create(_method.ContainingType, NullableAnnotation.NotAnnotated);
                var instance = _logic.GetSort(type.Type) == Logic.Ref ? s_this : new Variable(s_this.Name, _logic.GetSort(type.Type));
                CurrentScope = CurrentScope with { This = instance };
                if (_isConstructor)
                    AssumeNewObject(instance);
                else
                    Assume(_logic.GetFacts(instance, type, s_heap));
            }

            var parameters = _method.Parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var value = _logic.GetParameter(parameter);
                var old = new Variable(".old." + value.Name, value.Sort);
                CurrentScope = CurrentScope with { Variables = CurrentScope.Variables.SetItem(parameter, value), OldVariables = CurrentScope.OldVariables.SetItem(parameter, old) };
                if (parameter.RefKind != RefKind.Out)
                {
                    Assume(_logic.GetFacts(value, ContractManager.GetInputType(parameter), s_oldHeap));
                    if (_contracts.GetSubsetType(parameter) is { } subset)
                        Assume(_logic.GetSubsetCondition(subset, value));
                }

                Assign(old, value);
            }

            foreach (var invariant in invariants ?? _logic.GetRequiredInvariants(_method, s_heap, CurrentScope.This, _method.Parameters.SelectAsArray(p => CurrentScope.Variables[p])))
                Assume(invariant);

            // The clauses of a partial method mention the parameters of its other part.
            var contractParameters = _contract.Own.Method.Parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (contractParameters[i] != (object)parameters[i])
                {
                    CurrentScope = CurrentScope with
                    {
                        Variables = CurrentScope.Variables.SetItem(contractParameters[i], CurrentScope.Variables[parameters[i]]),
                        OldVariables = CurrentScope.OldVariables.SetItem(contractParameters[i], CurrentScope.OldVariables[parameters[i]]),
                    };
                }
            }
        }

        /// <summary>The arguments that the member has received, for the clauses that its callers read.</summary>
        private ImmutableArray<Expr> EntryArguments => _method.Parameters.SelectAsArray(p => CurrentScope.OldVariables[p]);

        /// <summary>The values of the parameters when the member returns: the caller only sees the assignments to the references.</summary>
        private ImmutableArray<Expr> ExitArguments => _method.Parameters.SelectAsArray(p => p.RefKind is RefKind.Ref or RefKind.Out ? CurrentScope.Variables[p] : CurrentScope.OldVariables[p]);

        private Scope CreateEntryScope(MethodSymbol origin) => _logic.CreateScope(origin, s_oldHeap, s_oldHeap, CurrentScope.This, EntryArguments);

        private Scope CreateExitScope(MethodSymbol origin, Expr? result)
            => _logic.CreateScope(origin, s_heap, s_oldHeap, CurrentScope.This, ExitArguments, result, EntryArguments);

        private Variable? GetResult()
            => _contracts.GetResultType(_method) is { HasType: true } type ? new Variable(".result", _logic.GetSort(type.Type)) : null;

        /// <summary>Checks that each clause has a meaning, under the assumption of the clauses that precede it.</summary>
        private void TranslateContract()
        {
            var own = _contract.Own;
            if (own.Requires.IsEmpty && own.Ensures.IsEmpty && own.Throws.IsEmpty && own.Modifies.IsEmpty && own.Reads.IsEmpty && own.Decreases.IsEmpty)
                return;

            StartProcedure("contract of " + Program.Name);
            AssumeEntry();
            SetMeasure();
            foreach (var clause in own.Requires)
            {
                // A guard computes with the integers of the machine. The other conditions are mathematics.
                _isGhost = clause.Exception is null;
                AssumeWellFormed(clause.Condition, CreateEntryScope(_method));
            }

            _isGhost = true;

            foreach (var expression in own.Reads.Concat(own.Modifies).Concat(own.Decreases))
                CheckWellFormed(expression, CreateEntryScope(_method), CurrentContext);

            if (!own.Ensures.IsEmpty || own.Throws.Any(t => t.Condition is not null))
            {
                if (_contracts.IsTaskMethod(_method) || _contracts.IsIteratorMethod(_method))
                    Suspend();
                else if (!_isPure)
                    ChangeHeap(s_oldHeap, GetFrame(), _isConstructor ? CurrentScope.This : null);

                foreach (var parameter in _method.Parameters)
                {
                    if (parameter.RefKind is RefKind.Ref or RefKind.Out)
                    {
                        Emit(new Havoc((Variable)CurrentScope.Variables[parameter]));
                        Assume(_logic.GetFacts(CurrentScope.Variables[parameter], ContractManager.GetOutputType(parameter), s_heap));
                    }
                }

                InBranch(() =>
                {
                    var result = GetResult();
                    if (result is not null)
                    {
                        Assume(_logic.GetFacts(result, _contracts.GetResultType(_method), s_heap));
                        if (_contracts.GetSubsetType(_method) is { } subset)
                            Assume(_logic.GetSubsetCondition(subset, result));

                        AssumeValueOfPureMember(result);
                    }

                    foreach (var parameter in _method.Parameters)
                        Assume(GetConditionalNotNull(parameter, CurrentScope.Variables[parameter], result));

                    foreach (var invariant in _logic.GetEnsuredInvariants(_method, s_heap, s_oldHeap, CurrentScope.This, ExitArguments, result))
                        Assume(invariant);

                    _isPostcondition = true;
                    foreach (var clause in _contract.Ensures)
                    {
                        if (clause.Origin == (object)_method)
                            AssumeWellFormed(clause.Content, CreateExitScope(_method, result));
                        else
                            Assume(_logic.Translate(clause.Content, CreateExitScope(clause.Origin, result)));
                    }

                    _isPostcondition = false;
                });

                foreach (var clause in own.Throws)
                {
                    if (clause.Condition is { } condition)
                    {
                        InBranch(() =>
                        {
                            // The body must restore the invariants before it throws (CheckInvariants), so the clause can rely on them, as an ensures does.
                            if (!_isConstructor)
                            {
                                foreach (var invariant in _logic.GetEnsuredInvariants(_method, s_heap, s_oldHeap, CurrentScope.This, ExitArguments, result: null))
                                    Assume(invariant);
                            }

                            AssumeWellFormed(condition, CreateExitScope(_method, result: null));
                        });
                    }
                }
            }

            _isGhost = false;
        }

        private void AssumeWellFormed(BoundExpression condition, Scope scope)
        {
            CheckWellFormed(condition, scope, CurrentContext);
            Assume(_logic.Translate(condition, scope));
        }

        private bool _isPostcondition;

        /// <summary>The result of a pure member is the value of its function: this is what its own postconditions say of it.</summary>
        private void AssumeValueOfPureMember(Expr result)
        {
            if (_isPure && !_method.Parameters.Any(p => p.RefKind is not (RefKind.None or RefKind.In)))
                Assume(Expr.Equal(_logic.Call(syntax: null, _method, CurrentScope.This, EntryArguments, new Scope { Heap = s_oldHeap, OldHeap = s_oldHeap }), result));
        }

        #endregion
    }
}
