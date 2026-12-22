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
using Roslyn.Utilities;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    internal sealed partial class MemberVerifier
    {
        /// <summary>The <c>try</c> statements that contain the current statement.</summary>
        private ImmutableStack<Handler> _handlers = [];

        /// <param name="Calls">The calls of local functions that contain the statement.</param>
        private sealed record Handler(ImmutableArray<BoundCatchBlock> Catches, BoundBlock? Finally, Block End, ImmutableStack<LocalCall> Calls);

        private BoundBlock? _body;

        /// <summary>The target of a jump, with the <c>try</c> statements around it.</summary>
        private readonly Dictionary<LabelSymbol, (Block Block, ImmutableStack<Handler>? Handlers)> _labels = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<LabelSymbol> _placedLabels = new(ReferenceEqualityComparer.Instance);

        private void TranslateBody(BoundBlock body, ImmutableArray<BoundInitializer> initializers)
        {
            StartProcedure(Program.Name);
            AssumeEntry();
            SetMeasure();
            foreach (var clause in _contract.Requires)
                Assume(_logic.Translate(clause.Content.Condition, CreateEntryScope(clause.Origin)));

            _body = body;
            _frames = [new Frame(s_oldHeap, GetFrame())];
            _isGhost = _contracts.IsGhost(_method);
            if (_contracts.IsIteratorMethod(_method))
                Assign(GetResult()!, _logic.GetDefaultValue(_contracts.GetResultType(_method).Type, body.Syntax));

            foreach (var initializer in initializers)
            {
                if (initializer is not BoundFieldEqualsValue { Field: var field, Value: var value })
                    throw Logic.Unsupported(initializer, "this initializer");

                // The initializer of a property gives its value to the hidden field.
                Write(
                    new Target(value)
                    {
                        Reference = field.IsStatic ? _logic.GetStaticObject(field.ContainingType) : CurrentScope.This,
                        Field = field,
                        Type = field.TypeWithAnnotations,
                        Subset = _logic.GetSubsetType(field),
                    },
                    Evaluate(value), value);
            }

            Visit(body);
            Return(null, body);
        }

        private void VisitAll(ImmutableArray<BoundStatement> statements)
        {
            foreach (var statement in statements)
                Visit(statement);
        }

        private void Visit(BoundStatement? node)
        {
            switch (node)
            {
                case null or BoundNoOpStatement or BoundLocalFunctionStatement:
                    break;

                case BoundBlock block:
                    var revealed = CurrentScope.Revealed;
                    var locals = _locals;
                    VisitAll(block.Statements);
                    _locals = locals;
                    CurrentScope = CurrentScope with { Revealed = revealed };
                    break;

                case BoundStatementList list:
                    VisitAll(list.Statements);
                    break;

                case BoundSequencePoint point:
                    Visit(point.StatementOpt);
                    break;

                case BoundSequencePointWithSpan point:
                    Visit(point.StatementOpt);
                    break;

                case BoundExpressionStatement { Expression: BoundThrowExpression expression }:
                    EvaluateThrow(expression.Expression, node);
                    break;

                case BoundExpressionStatement statement:
                    Evaluate(statement.Expression, isUsed: false);
                    break;

                case BoundLocalDeclaration declaration:
                    VisitLocalDeclaration(declaration);
                    break;

                case BoundMultipleLocalDeclarations declarations:
                    foreach (var declaration in declarations.LocalDeclarations)
                        VisitLocalDeclaration(declaration);

                    break;

                case BoundIfStatement conditional:
                    VisitIf(conditional);
                    break;

                case BoundWhileStatement loop:
                    VisitLoop(loop, loop.Condition, loop.Body, increment: null, loop.Syntax.Location);
                    break;

                case BoundForStatement loop:
                    var outerLocals = _locals;
                    Visit(loop.Initializer);
                    VisitLoop(loop, loop.Condition, loop.Body, loop.Increment, loop.Syntax.Location);
                    _locals = outerLocals;
                    break;

                case BoundForEachStatement loop:
                    VisitForEach(loop);
                    break;

                case BoundReturnStatement { RefKind: RefKind.None } statement:
                    Return(statement.ExpressionOpt, statement);
                    break;

                case BoundYieldReturnStatement statement:
                    VisitYield(statement);
                    break;

                case BoundYieldBreakStatement:
                    Return(null, node);
                    break;

                case BoundLabeledStatement labeled:
                    PlaceLabel(labeled.Label);
                    Visit(labeled.Body);
                    break;

                case BoundLabelStatement label:
                    PlaceLabel(label.Label);
                    break;

                case BoundBreakStatement jump:
                    Jump(jump.Label, jump);
                    break;

                case BoundContinueStatement jump:
                    Jump(jump.Label, jump);
                    break;

                case BoundGotoStatement jump:
                    if (_placedLabels.Contains(jump.Label))
                        throw Logic.Unsupported(jump, "a 'goto' that goes back");

                    Jump(jump.Label, jump);
                    break;

                case BoundSwitchStatement statement:
                    VisitSwitch(statement);
                    break;

                case BoundThrowStatement { ExpressionOpt: { } expression } statement:
                    EvaluateThrow(expression, statement);
                    break;

                case BoundThrowStatement statement:
                    var (exception, exceptionType) = _caught.Peek();
                    Throw(exception, exceptionType, statement);
                    break;

                case BoundTryStatement statement:
                    VisitTry(statement);
                    break;

                case BoundContractStatement { Content: var content }:
                    VisitContent(content);
                    break;

                default:
                    throw Logic.Unsupported(node, getDescription(node));
            }

            static string getDescription(BoundStatement node) => node.Syntax switch
            {
                LockStatementSyntax => "a 'lock' statement",
                DoStatementSyntax => "a 'do' statement",
                UsingStatementSyntax => "a 'using' statement",
                LocalDeclarationStatementSyntax => "a 'using' declaration",
                UnsafeStatementSyntax or FixedStatementSyntax => "unsafe code",
                _ => $"the construct '{node.Kind}'",
            };
        }

        private void VisitLocalDeclaration(BoundLocalDeclaration node)
        {
            var local = node.LocalSymbol;
            if (local.RefKind != RefKind.None)
                throw Logic.Unsupported(node, "a local variable that is a reference");

            // A constant is replaced by its value.
            if (local.IsConst)
                return;

            var variable = _logic.GetLocal(local, CurrentScope);
            if (node.InitializerOpt is { } initializer)
            {
                var value = Evaluate(initializer);
                Write(new Target(new BoundLocal(node.Syntax, isInUnsafeRegion: false, local, constantValueOpt: null, type: local.Type)) { Variable = variable, Type = local.TypeWithAnnotations, Subset = _contracts.GetSubsetType(local) }, value, initializer);
            }
            else
            {
                // In a loop, the previous iteration has left a value. A contract can read the variable before its first assignment.
                Emit(new Havoc(variable));
                Assume(GetLocalFacts(local, variable));
            }

            AddLocal(local);
        }

        /// <summary>What every assignment of the variable has checked.</summary>
        private Expr GetLocalFacts(LocalSymbol local, Expr value)
        {
            bool isGhost = _isGhost || _contracts.IsDeclaredGhost(local);
            return Expr.And(
                _logic.GetFacts(value, local.TypeWithAnnotations, s_heap, isGhost, isNullChecked: Logic.IsNonNullable(local.TypeWithAnnotations)),
                _contracts.GetSubsetType(local) is { } subset ? _logic.GetSubsetCondition(subset, value) : Expr.True);
        }

        private void VisitIf(BoundIfStatement node)
        {
            var condition = Snapshot(Evaluate(node.Condition), "condition");
            var origin = _block;
            var end = CreateBlock("endif");
            MoveTo(CreateBlock("then"));
            Assume(condition);
            Visit(node.Consequence);
            _block.Successors.Add(end);

            _block = origin;
            MoveTo(CreateBlock("else"));
            Assume(Expr.Not(condition));
            Visit(node.AlternativeOpt);
            MoveTo(end);
        }

        #region Jumps

        /// <remarks>The name of a generated label contains the number of labels that the process has created: it is not reproducible.</remarks>
        private Block GetLabel(LabelSymbol label)
        {
            if (!_labels.TryGetValue(label, out var target))
                _labels.Add(label, target = (CreateBlock(label is SourceLabelSymbol ? label.Name : "label"), null));

            return target.Block;
        }

        /// <summary>
        /// Visits a block that is translated once for each path that enters it, such as a <c>finally</c> block: each copy has its own labels.
        /// No jump enters such a block.
        /// </summary>
        private void VisitCopy(BoundBlock? body)
        {
            if (body is null)
                return;

            foreach (var label in LabelCollector.Collect(body))
            {
                _labels.Remove(label);
                _placedLabels.Remove(label);
            }

            Visit(body);
        }

        private sealed class LabelCollector : ContractTreeWalker
        {
            private readonly List<LabelSymbol> _labels = [];

            internal static List<LabelSymbol> Collect(BoundNode node)
            {
                var collector = new LabelCollector();
                collector.Visit(node);
                return collector._labels;
            }

            public override BoundNode? Visit(BoundNode? node)
            {
                switch (node)
                {
                    case BoundLoopStatement loop:
                        _labels.Add(loop.BreakLabel);
                        _labels.Add(loop.ContinueLabel);
                        break;

                    case BoundSwitchStatement statement:
                        _labels.Add(statement.BreakLabel);
                        break;

                    case BoundSwitchLabel label:
                        _labels.Add(label.Label);
                        break;

                    case BoundLabelStatement label:
                        _labels.Add(label.Label);
                        break;

                    case BoundLabeledStatement label:
                        _labels.Add(label.Label);
                        break;
                }

                return base.Visit(node);
            }
        }

        private void DeclareLabel(LabelSymbol label) => _labels[label] = (GetLabel(label), _handlers);

        private void PlaceLabel(LabelSymbol label)
        {
            _placedLabels.Add(label);
            MoveTo(GetLabel(label));

            // The state that "old@label" refers to.
            if (label is SourceLabelSymbol)
            {
                var variables = CurrentScope.Variables;
                foreach (var symbol in _locals.Cast<Symbol>().Concat(VisibleParameters))
                {
                    var current = symbol is LocalSymbol local ? _logic.GetLocal(local, CurrentScope) : CurrentScope.Variables[symbol];
                    variables = variables.SetItem(symbol, Keep($".{label.Name}.{symbol.Name}", current));
                }

                CurrentScope = CurrentScope with { Labels = CurrentScope.Labels.SetItem(label, (Keep($".{label.Name}.heap", s_heap), variables)) };
            }

            Variable Keep(string name, Expr value)
            {
                var variable = new Variable(name, value.Sort);
                Emit(new Assign(variable, value));
                return variable;
            }
        }

        private void Jump(LabelSymbol label, BoundNode node)
        {
            var target = GetLabel(label);
            if (_labels[label].Handlers is { } handlers)
                RunFinally(handlers);
            else if (_handlers.Any(h => h.Finally is not null))
                throw Logic.Unsupported(node, "a 'goto' that leaves a 'try' statement");

            _block.Successors.Add(target);
            EndPath();
        }

        /// <summary>Runs the <c>finally</c> blocks that a jump leaves, from the inner one to the outer one.</summary>
        private void RunFinally(ImmutableStack<Handler> target)
        {
            var origin = _handlers;
            while (_handlers != target && !_handlers.IsEmpty)
            {
                _handlers = _handlers.Pop(out var handler);
                VisitCopy(handler.Finally);
            }

            _handlers = origin;
        }

        private void Return(BoundExpression? value, BoundNode node)
        {
            if (!_calls.IsEmpty)
            {
                ReturnFromLocal(value, _calls.Peek());
                return;
            }

            var result = GetResult();
            if (value is not null && result is not null)
            {
                if (ContractManager.IsResultMaybeNull(_method) && !_contracts.IsTaskMethod(_method) && !_contracts.IsIteratorMethod(_method))
                    AdmitNull(value);

                var returned = Evaluate(value);
                CheckValue(value, returned, _contracts.GetResultType(_method), _contracts.GetSubsetType(_method), CurrentScope, CurrentContext);
                CheckOwned(value, returned, container: null);
                Assign(result, Track(value, returned));
            }

            RunFinally([]);
            CheckPostconditions(result, value ?? node);
            EndPath();
        }

        private void CheckPostconditions(Variable? result, BoundNode node)
        {
            if (_isConstructor && !CallsOtherConstructor)
                CheckInitialized(MemberLocation);

            if (result is not null)
                AssumeValueOfPureMember(result);

            CheckInvariants(result, node);
            CheckNullFlowOnExit(result, node);
            foreach (var clause in _contract.Ensures)
            {
                bool isOwn = clause.Origin == (object)_method;
                Check(
                    _logic.Translate(clause.Content, CreateExitScope(clause.Origin, result) with { Revealed = CurrentScope.Revealed }),
                    isOwn ? VerificationDiagnostic.PostconditionMightNotHold : VerificationDiagnostic.InheritedPostconditionMightNotHold,
                    isOwn ? clause.Content.Syntax.Location : MemberLocation,
                    CurrentContext,
                    related: isOwn ? node.Syntax.Location : clause.Content.Syntax.Location,
                    isOwn ? MemberName : clause.Origin.AssociatedSymbol ?? clause.Origin);
            }
        }

        /// <summary>
        /// A <c>ref</c> or <c>out</c> parameter that admits null in the body gives back a value of its type, except where
        /// <c>[MaybeNull]</c> or <c>[MaybeNullWhen(b)]</c> allows null: the attribute is a postcondition.
        /// </summary>
        private void CheckNullFlowOnExit(Expr? result, BoundNode node)
        {
            foreach (var parameter in _method.Parameters)
            {
                var flow = ContractManager.GetNullFlow(parameter);
                if (parameter.RefKind is not (RefKind.Ref or RefKind.Out) || flow == FlowAnalysisAnnotations.None)
                    continue;

                var value = CurrentScope.Variables[parameter];
                var condition = (flow & FlowAnalysisAnnotations.MaybeNull) == FlowAnalysisAnnotations.None
                    ? GetNotNull(parameter, value) ?? Expr.True
                    : GetConditionalNotNull(parameter, value, result);
                if (condition != Expr.True)
                    Check(condition, VerificationDiagnostic.PostconditionMightNotHold, parameter.GetFirstLocation(), CurrentContext, related: node.Syntax.Location, MemberName);
            }
        }

        /// <summary>What <c>[MaybeNullWhen(b)]</c> says of a <c>ref</c> or <c>out</c> parameter: it is not null when the result is not <c>b</c>.</summary>
        private Expr GetConditionalNotNull(ParameterSymbol parameter, Expr value, Expr? result)
        {
            var flow = ContractManager.GetNullFlow(parameter) & FlowAnalysisAnnotations.MaybeNull;
            if (result is null || flow is FlowAnalysisAnnotations.None or FlowAnalysisAnnotations.MaybeNull || GetNotNull(parameter, value) is not { } notNull)
                return Expr.True;

            return Expr.Implies(flow == FlowAnalysisAnnotations.MaybeNullWhenTrue ? Expr.Not(result) : result, notNull);
        }

        /// <summary>The value is not the one that the type of the parameter excludes, or null when the type excludes none.</summary>
        private Expr? GetNotNull(ParameterSymbol parameter, Expr value)
            => Logic.IsNonNullable(parameter.TypeWithAnnotations) && _logic.GetExcluded(parameter.Type) is { } none && none.Sort == value.Sort
                ? Expr.Not(Expr.Equal(value, none))
                : null;

        private void CheckInvariants(Expr? result, BoundNode node)
        {
            foreach (var invariant in _logic.GetEnsuredInvariants(_method, s_heap, s_oldHeap, CurrentScope.This, ExitArguments, result))
                Check(invariant, VerificationDiagnostic.InvariantMightNotHoldOnExit, MemberLocation, CurrentContext, related: node.Syntax.Location, _method.ContainingType);
        }

        private bool CallsOtherConstructor
            => _method.GetNonNullSyntaxNode() is ConstructorDeclarationSyntax { Initializer.RawKind: (int)SyntaxKind.ThisConstructorInitializer };

        #endregion

        #region Exceptions

        private readonly Stack<(Expr Exception, TypeSymbol Type)> _caught = new();

        private void EvaluateThrow(BoundExpression node, BoundNode statement)
        {
            var exception = Snapshot(Evaluate(node), "exception");
            CheckNotNull(node, WithValue(node, exception), CurrentContext);

            // "throw new E()" converts E to System.Exception: the object thrown is still an E, which decides the "catch" and the "throws" clauses.
            var type = node is BoundConversion { Conversion.IsReference: true, Operand.Type: { } operandType } ? operandType : node.Type!;
            Throw(exception, type, statement);
        }

        /// <summary>Follows an exception to the block that catches it, or to the caller.</summary>
        /// <param name="type">What is known of the type of the exception.</param>
        private void Throw(Expr exception, TypeSymbol type, BoundNode node)
        {
            var origin = _handlers;
            var calls = _calls;
            while (!_handlers.IsEmpty)
            {
                _handlers = _handlers.Pop(out var handler);
                _calls = handler.Calls;
                var outer = _handlers;
                foreach (var clause in handler.Catches)
                {
                    bool isCertain = clause.ExceptionTypeOpt is null || IsDerivedFrom(type, clause.ExceptionTypeOpt);
                    if (!isCertain && !IsDerivedFrom(clause.ExceptionTypeOpt!, type))
                        continue;

                    // Only the filter can refuse an exception that has the right type.
                    var rest = CreateBlock("uncaught");
                    if (!isCertain || clause.ExceptionFilterOpt is null)
                        _block.Successors.Add(rest);

                    MoveTo(CreateBlock("catch"));
                    if (!isCertain)
                        Assume(_logic.IsInstance(exception, clause.ExceptionTypeOpt!));

                    // An exception in the block goes through the "finally" block of the same statement.
                    if (handler.Finally is not null)
                        _handlers = outer.Push(handler with { Catches = [] });

                    _caught.Push((exception, isCertain ? type : clause.ExceptionTypeOpt!));
                    var locals = _locals;
                    if (clause.ExceptionSourceOpt is BoundLocal { LocalSymbol: var local })
                        Assign(_logic.GetLocal(local, CurrentScope), exception);

                    if (clause.ExceptionFilterOpt is { } filter)
                    {
                        isCertain = false;
                        var condition = Evaluate(filter);
                        var filtered = _block;
                        MoveTo(CreateBlock("refused"));
                        Assume(Expr.Not(condition));
                        _block.Successors.Add(rest);
                        _block = filtered;
                        MoveTo(CreateBlock("accepted"));
                        Assume(condition);
                    }

                    VisitCopy(clause.Body);
                    _locals = locals;
                    _caught.Pop();
                    _handlers = outer;
                    VisitCopy(handler.Finally);
                    _block.Successors.Add(handler.End);

                    StartBlock(rest);
                    if (isCertain)
                    {
                        Assume(Expr.False);
                        EndPath();
                        _handlers = origin;
                        _calls = calls;
                        return;
                    }

                    if (clause.ExceptionFilterOpt is null)
                        Assume(Expr.Not(_logic.IsInstance(exception, clause.ExceptionTypeOpt!)));
                }

                VisitCopy(handler.Finally);
            }

            _handlers = origin;
            _calls = calls;

            // The caller of a member that throws still reads its reference parameters.
            CheckNullFlowOnExit(result: null, node);

            // The caller only knows the exceptions that are declared.
            bool isDeclared = false;
            foreach (var clause in _contract.Throws)
            {
                bool isCertain = IsDerivedFrom(type, clause.Content.Exception);
                if (!isCertain && !IsDerivedFrom(clause.Content.Exception, type))
                    continue;

                var isInstance = isCertain ? Expr.True : _logic.IsInstance(exception, clause.Content.Exception);
                if (clause.Content.Condition is { } condition)
                {
                    bool isOwn = clause.Origin == (object)_method;
                    Check(
                        _logic.Translate(condition, CreateExitScope(clause.Origin, result: null) with { Revealed = CurrentScope.Revealed }),
                        isOwn ? VerificationDiagnostic.ExceptionalPostconditionMightNotHold : VerificationDiagnostic.InheritedPostconditionMightNotHold,
                        isOwn ? clause.Content.Syntax.Location : MemberLocation,
                        CurrentContext.Assume(isInstance),
                        related: node.Syntax.Location,
                        isOwn ? MemberName : clause.Origin.AssociatedSymbol ?? clause.Origin);
                }

                if (!_isConstructor)
                    CheckInvariants(result: null, node);

                isDeclared |= isCertain;
                Assume(Expr.Not(isInstance));
            }

            if (!isDeclared)
                Check(Expr.False, VerificationDiagnostic.UndeclaredException, node.Syntax.Location, CurrentContext, related: null, type);

            EndPath();
        }

        private static bool IsDerivedFrom(TypeSymbol type, TypeSymbol parent)
        {
            var discarded = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            return type.IsEqualToOrDerivedFrom(parent, TypeCompareKind.AllIgnoreOptions, ref discarded);
        }

        private void VisitTry(BoundTryStatement node)
        {
            var end = CreateBlock("endtry");
            var outer = _handlers;
            _handlers = outer.Push(new Handler(node.CatchBlocks, node.FinallyBlockOpt, end, _calls));
            Visit(node.TryBlock);
            _handlers = outer;
            VisitCopy(node.FinallyBlockOpt);
            MoveTo(end);
        }

        #endregion

        private void VisitSwitch(BoundSwitchStatement node)
        {
            var value = Snapshot(Evaluate(node.Expression));
            DeclareLabel(node.BreakLabel);
            var locals = _locals;

            // The order of the labels decides, and "default" is the last one, wherever it is written.
            var sections = node.SwitchSections.SelectAsArray(s => (Section: s, Block: CreateBlock("section")));
            foreach (var (section, block) in sections)
            {
                foreach (var label in section.SwitchLabels)
                {
                    if (label.Label != (object?)node.DefaultLabel?.Label)
                    {
                        var next = CreateBlock("case");
                        EnterCase(value, node.Expression.Type!, label.Pattern, label.WhenClause, next);
                        _block.Successors.Add(GetLabel(label.Label));
                        StartBlock(next);
                    }
                }
            }

            if (node.DefaultLabel is { } defaultLabel)
            {
                _block.Successors.Add(GetLabel(defaultLabel.Label));
            }
            else
            {
                // A datatype or a union is made to be analyzed case by case.
                if (_contracts.IsDatatype(node.Expression.Type) || Logic.IsUnion(node.Expression.Type))
                    Check(Expr.False, VerificationDiagnostic.MatchNotExhaustive, node.Expression, CurrentContext);

                _block.Successors.Add(GetLabel(node.BreakLabel));
            }

            foreach (var (section, block) in sections)
            {
                EndPath();
                foreach (var label in section.SwitchLabels)
                    StartLabel(label.Label, block);

                StartBlock(block);
                VisitAll(section.Statements);
            }

            EndPath();
            _locals = locals;
            MoveTo(GetLabel(node.BreakLabel));

            void StartLabel(LabelSymbol label, Block block)
            {
                StartBlock(GetLabel(label));
                _block.Successors.Add(block);
            }
        }

        #region Loops

        private void VisitLoop(BoundLoopStatement node, BoundExpression? condition, BoundStatement body, BoundStatement? increment, Location location)
        {
            VisitLoop(
                node, GetLoopContract(body), [], isInfinite: condition is null,
                () => condition is null ? Expr.True : Evaluate(condition),
                () => Visit(body),
                () => Visit(increment),
                contract => contract is null || contract.Decreases.IsEmpty ? GetMeasures(condition) : [],
                location);
        }

        /// <summary>The clauses of a loop are the first statement of its body.</summary>
        private static LoopContractContent? GetLoopContract(BoundStatement body) => body switch
        {
            BoundBlock { Statements: [var first, ..] } => GetLoopContract(first),
            BoundStatementList { Statements: [var first, ..] } => GetLoopContract(first),
            BoundContractStatement { Content: LoopContractContent contract } => contract,
            _ => null,
        };

        /// <summary>
        /// The differences between the two sides of the comparisons of the condition: <c>n - i</c> for <c>i &lt; n</c>.
        /// </summary>
        private static List<Func<Logic, Scope, Expr>> GetMeasures(BoundExpression? condition)
        {
            var result = new List<Func<Logic, Scope, Expr>>();
            visit(condition);
            return result;

            void visit(BoundExpression? node)
            {
                if (node is not BoundBinaryOperator binary)
                    return;

                var (low, high) = binary.OperatorKind.Operator() switch
                {
                    BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual => (binary.Left, binary.Right),
                    BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual => (binary.Right, binary.Left),
                    _ => (null, null),
                };
                if (low is not null)
                {
                    result.Add((logic, scope) => logic.Translate(high!, scope) is { } h && logic.Translate(low, scope) is { } l && h.Sort == Sort.Int && l.Sort == Sort.Int ? h - l : Expr.Int(0));
                }
                else if (binary.OperatorKind.IsLogical() && binary.OperatorKind.Operator() == BinaryOperatorKind.And)
                {
                    visit(binary.Left);
                    visit(binary.Right);
                }
            }
        }

        /// <param name="facts">The conditions that hold at each iteration by construction.</param>
        private void VisitLoop(
            BoundLoopStatement node, LoopContractContent? contract, ImmutableArray<Expr> facts, bool isInfinite,
            Func<Expr> evaluateCondition, Action translateBody, Action translateIncrement, Func<LoopContractContent?, List<Func<Logic, Scope, Expr>>> inferMeasures, Location location)
        {
            DeclareLabel(node.BreakLabel);
            DeclareLabel(node.ContinueLabel);
            var locals = _locals;
            var frames = _frames;
            var before = Snapshot(s_heap, "heap");
            if (contract is { Modifies.IsDefault: false })
            {
                var items = contract.Modifies;
                foreach (var item in items)
                    CheckWellFormed(item, ClauseScope, new Context(IsGhost: true));

                _frames = _frames.Add(new Frame(before, items.SelectAsArray(i => Snapshot(_logic.GetFrameItem(s_heap, _logic.Translate(i, ClauseScope), i.Type), "frame"))));
            }

            var known = (_contracts.IsIteratorMethod(_method) ? [_logic.GetFacts(GetResult()!, _contracts.GetResultType(_method), s_heap)] : Array.Empty<Expr>())
                .Concat(_locals.Select(l => GetLocalFacts(l, _logic.GetLocal(l, CurrentScope))))
                .Concat(VisibleParameters.Select(p => _logic.GetFacts(CurrentScope.Variables[p], ContractManager.GetVariableType(p), s_heap)))
                .Concat([Logic.IsGood(s_heap), StillAllocated(before)])
                // An asynchronous member only knows its own writes, until the next "await". An iterator also, until the next "yield return".
                .Concat(AwaitFinder.Find(node) ? [ReadOnlyUnchanged(before)] : _frames.Select(f => _method.IsAsync || _method.IsIterator ? Unchanged(before, f.Items, start: f.Heap) : Unchanged(f.Heap, f.Items)))
                .Concat(facts)
                .ToImmutableArray();

            var origin = _block;
            int firstBlock = _procedure.Blocks.Count;
            var head = CreateBlock("loop");
            MoveTo(head);
            var invariants = contract?.Invariants ?? [];
            var values = GetVisibleValues();
            head.Invariants =
            [
                .. known.Where(k => k != Expr.True).Select(k => new Invariant(k, Entry: null, Maintained: null, [])),
                .. invariants.SelectMany(i => Split(_logic.Translate(i, ClauseScope)).Select(part => new Invariant(
                    part,
                    CreateObligation(VerificationDiagnostic.InvariantMightNotHoldOnEntry, i.Syntax.Location, location, []),
                    CreateObligation(VerificationDiagnostic.InvariantMightNotBeMaintained, i.Syntax.Location, location, []),
                    values))),
            ];

            // The measure is the one of the state where the condition is evaluated.
            bool isTerminating = !_contract.HasDecreasesStar && contract?.DecreasesStar is null;
            var measures = contract is { Decreases.IsEmpty: false }
                ? contract.Decreases.Select<BoundExpression, Func<Logic, Scope, Expr>>(d => (_, scope) => GetSize(_logic.Translate(d, scope)) ?? throw Logic.Unsupported(d, "this type of measure")).ToList()
                : inferMeasures(contract);
            var current = isTerminating ? measures.SelectAsArray(m => Snapshot(m(_logic, ClauseScope), "measure")) : [];

            var condition = Snapshot(evaluateCondition(), "condition");
            var test = _block;
            if (!isInfinite)
            {
                MoveTo(CreateBlock("exit"));
                Assume(Expr.Not(condition));
                _block.Successors.Add(GetLabel(node.BreakLabel));
            }

            _block = test;
            MoveTo(CreateBlock("iteration"));
            Assume(condition);
            translateBody();
            MoveTo(GetLabel(node.ContinueLabel));
            translateIncrement();
            if (isTerminating)
            {
                Check(
                    measures.Count == 0 ? Expr.False : Decreases(measures.SelectAsArray(m => m(_logic, ClauseScope)), current),
                    VerificationDiagnostic.TerminationMightFail,
                    contract is { Decreases: [var first, ..] } ? first.Syntax.Location : location,
                    CurrentContext,
                    related: location,
                    measures.Count == 0 ? "no measure can be inferred for this loop, which needs a 'decreases' clause" : "the measure might not decrease at each iteration");
            }

            _block.Successors.Add(head);
            EndPath();

            // The good formation of the clauses, in any state that an iteration can reach.
            if (contract is { Invariants.IsEmpty: false } or { Decreases.IsEmpty: false })
            {
                var modified = _procedure.Blocks.Skip(firstBlock).SelectMany(b => b.Statements)
                    .Select(s => s switch { Assign assign => assign.Target, Havoc havoc => havoc.Target, _ => null }).OfType<Variable>().Distinct().ToList();
                _block = origin;
                MoveTo(CreateBlock("clauses"));
                foreach (var variable in modified)
                    Emit(new Havoc(variable));

                foreach (var fact in known)
                    Assume(fact);

                var isGhost = _isGhost;
                _isGhost = true;
                foreach (var invariant in contract.Invariants)
                    AssumeWellFormed(invariant, CurrentScope);

                foreach (var measure in contract.Decreases)
                    CheckWellFormed(measure, CurrentScope, CurrentContext);

                _isGhost = isGhost;
            }

            EndPath();
            _locals = locals;
            _frames = frames;
            MoveTo(GetLabel(node.BreakLabel));
        }

        private static IEnumerable<Expr> Split(Expr condition) => condition is Application { Function: "and" } and ? and.Arguments : [condition];

        /// <summary>A loop over the elements of a sequence: the one of an array, or the model of a collection.</summary>
        private void VisitForEach(BoundForEachStatement node)
        {
            var expression = node.Expression is BoundConversion { Conversion.IsImplicit: true, Operand: var inner } ? inner : node.Expression;
            if (node.EnumeratorInfoOpt is { IsAsync: true } || node.IterationVariables is not [var variable] || variable.RefKind != RefKind.None || node.DeconstructionOpt is not null || expression.Type is not { } type)
                throw Logic.Unsupported(node, "this 'foreach' statement");

            // The model of an iterator is the sequence of its elements.
            bool isIterator = expression is BoundCall call && _contracts.IsIteratorMethod(call.Method);
            if (isIterator)
            {
                _enumerated.Add(expression);
                type = _contracts.GetResultType(((BoundCall)expression).Method).Type;
            }

            var collection = Snapshot(Evaluate(expression), "collection");
            var start = isIterator ? Snapshot(s_heap, "heap") : s_heap;
            if (!isIterator)
                CheckNotNull(expression, WithValue(expression, collection), CurrentContext);

            var model = GetModel(type, expression);
            var sequence = Snapshot(model(s_heap, collection), "model");
            var contract = GetLoopContract(node.Body);
            var index = contract?.GhostIndex is { } ghostIndex ? _logic.GetLocal(ghostIndex, CurrentScope) : CreateTemporary("index", Sort.Int);
            Emit(new Assign(index, Expr.Int(0)));
            var locals = _locals;
            if (contract?.GhostIndex is { } named)
                AddLocal(named);

            AssumeCount(node, type, collection);
            var iterated = _iterated;
            if (Logic.GetObject(collection) is var iteratedObject && iteratedObject.Sort == Logic.Ref)
                _iterated = _iterated.Add(iteratedObject);

            var length = Logic.SequenceLength(sequence);
            var element = _logic.GetLocal(variable, CurrentScope);
            var item = Logic.SequenceItem(sequence, index);
            var elementType = type is ArrayTypeSymbol array ? array.ElementTypeWithAnnotations
                : Logic.IsSpan(type) ? Logic.GetSpanElementType(type)
                : ContractManager.GetGhostElementType(GetModelType(type, expression));
            var converted = _logic.ApplyConversion(node.ElementConversion, item, elementType.Type, CurrentScope);
            if (converted.Sort != element.Sort)
                throw Logic.Unsupported(node, "a conversion of the elements of a 'foreach' statement");

            VisitLoop(
                node, contract,
                [Expr.Int(0) <= index, index <= length, Expr.Equal(model(s_heap, collection), sequence)],
                isInfinite: false,
                () =>
                {
                    if (isIterator)
                        Advance(start);

                    return index < length;
                },
                () =>
                {
                    // The elements have the type of the collection, which the compiler has checked.
                    Assume(_logic.GetFacts(item, elementType, s_heap));
                    CheckConversion(node, isExplicit: true, item, elementType.Type, variable.Type, CurrentContext);
                    Assign(element, converted);
                    if (Logic.IsNonNullable(variable.TypeWithAnnotations) && _logic.GetExcluded(variable.Type) is { } none)
                        Check(Expr.Not(Expr.Equal(element, none)), VerificationDiagnostic.NullForgivingUnproven, node.Expression, CurrentContext);

                    AddLocal(variable);
                    Visit(node.Body);
                },
                () => Assign(index, index + Expr.Int(1)),
                _ => [(_, _) => length - index],
                node.Syntax.Location);
            _iterated = iterated;
            _locals = locals;
        }

        /// <summary>
        /// Mentions the property <c>Count</c> of the collection, which is an <c>int</c>: its contract then bounds the length of the
        /// model, so that a counter of the elements cannot overflow.
        /// </summary>
        private void AssumeCount(BoundNode node, TypeSymbol type, Expr collection)
        {
            if (type.GetMembers("Count").OfType<PropertySymbol>().FirstOrDefault()?.GetMethod is { } getter
                && _contracts.IsPure(getter) && _contracts.GetEffectiveContract(getter) is { IsSpecified: true, Requires.IsEmpty: true })
            {
                Assume(_logic.GetFacts(_logic.Call(node.Syntax, getter, collection, [], CurrentScope), getter.ReturnTypeWithAnnotations, s_heap));
            }
        }

        private FieldSymbol GetModelField(TypeSymbol type, BoundExpression node)
        {
            for (var current = type as NamedTypeSymbol; current is not null; current = current.BaseTypeNoUseSiteDiagnostics)
            {
                var field = _contracts.GetGhostMembers(current, "Model").Concat(current.GetMembers("Model")).OfType<FieldSymbol>().FirstOrDefault(f => _contracts.IsDeclaredGhost(f));
                if (field is not null && ContractManager.GetGhostCollection(field.Type) == GhostCollectionKind.Sequence)
                    return field;
            }

            throw Logic.Unsupported(node, $"a 'foreach' statement over '{type}', which has no ghost sequence 'Model',");
        }

        private TypeSymbol GetModelType(TypeSymbol type, BoundExpression node)
            => ContractManager.GetGhostCollection(type) == GhostCollectionKind.Sequence ? type : GetModelField(type, node).Type;

        private Func<Expr, Expr, Expr> GetModel(TypeSymbol type, BoundExpression node)
        {
            if (type is ArrayTypeSymbol { IsSZArray: true } array)
                return (heap, reference) => Logic.ArrayElements(heap, reference, _logic.GetSort(array.ElementType, node.Syntax));

            if (Logic.IsSpan(type))
                return (heap, span) => _logic.SpanElements(heap, span, type, node.Syntax);

            if (ContractManager.GetGhostCollection(type) == GhostCollectionKind.Sequence)
                return (_, sequence) => sequence;

            var field = GetModelField(type, node);
            return (heap, reference) => _logic.ReadField(heap, reference, field, field.Type, node.Syntax);
        }

        #endregion

        #region Proofs

        private void VisitContent(ContractContent content)
        {
            var isGhost = _isGhost;
            _isGhost = true;
            switch (content)
            {
                // The loop has already read its clauses.
                case LoopContractContent:
                    break;

                case GhostStatementContent ghost:
                    Visit(ghost.Statement);
                    break;

                case AssertContent assert:
                    CheckWellFormed(assert.Condition, CurrentScope, CurrentContext);
                    if (assert.Proof is null)
                    {
                        CheckAssertion(assert.Condition, VerificationDiagnostic.AssertionMightNotHold);
                    }
                    else
                    {
                        InBranch(() =>
                        {
                            Visit(assert.Proof);
                            CheckAssertion(assert.Condition, VerificationDiagnostic.AssertionMightNotHold);
                        });
                        Assume(_logic.Translate(assert.Condition, CurrentScope));
                    }

                    break;

                case AssumeContent assume:
                    AssumeWellFormed(assume.Condition, CurrentScope);
                    break;

                case RevealContent reveal:
                    CurrentScope = CurrentScope with { Revealed = CurrentScope.Revealed.Add(reveal.Function.OriginalDefinition) };
                    break;

                case CalcContent calc:
                    VisitCalc(calc);
                    break;

                case ForAllStatementContent forAll:
                    VisitForAll(forAll);
                    break;

                default:
                    throw ExceptionUtilities.UnexpectedValue(content);
            }

            _isGhost = isGhost;
        }

        private void CheckAssertion(BoundExpression condition, VerificationDiagnostic diagnostic)
            => Check(_logic.Translate(condition, CurrentScope), diagnostic, condition, CurrentContext, MemberName);

        private void VisitCalc(CalcContent calc)
        {
            CheckWellFormed(calc.First, CurrentScope, CurrentContext);
            var previous = calc.First;
            foreach (var step in calc.Steps)
            {
                CheckWellFormed(step.Expression, CurrentScope, CurrentContext);
                var left = _logic.Translate(previous, CurrentScope);
                var right = _logic.Translate(step.Expression, CurrentScope);
                var relation = step.OperatorKind switch
                {
                    SyntaxKind.EqualsEqualsToken or SyntaxKind.LessThanEqualsEqualsGreaterThanToken => Logic.AreEqual(left, right, step.Expression),
                    SyntaxKind.ExclamationEqualsToken => Expr.Not(Logic.AreEqual(left, right, step.Expression)),
                    SyntaxKind.EqualsEqualsGreaterThanToken => Expr.Implies(left, right),
                    SyntaxKind.LessThanToken => left < right,
                    SyntaxKind.LessThanEqualsToken => left <= right,
                    SyntaxKind.GreaterThanToken => left > right,
                    SyntaxKind.GreaterThanEqualsToken => left >= right,
                    _ => throw ExceptionUtilities.UnexpectedValue(step.OperatorKind),
                };

                // The steps do not see each other: each one is a small proof.
                InBranch(() =>
                {
                    Visit(step.Hint);
                    Check(relation, VerificationDiagnostic.CalcStepMightNotHold, step.Expression, CurrentContext);
                });
                _pendingSteps.Add(relation);
                previous = step.Expression;
            }

            foreach (var relation in _pendingSteps)
                Assume(relation);

            _pendingSteps.Clear();
        }

        private readonly List<Expr> _pendingSteps = [];

        private void VisitForAll(ForAllStatementContent node)
        {
            var outer = CurrentScope;
            var context = CurrentContext;
            var scope = CurrentScope;
            foreach (var variable in node.Variables)
                (scope, context) = CheckVariable(variable, scope, context, out _);

            InBranch(() =>
            {
                // The bound variables are free here: the proof is the one of arbitrary values.
                var (inner, _, guards) = _logic.BindVariables(node.Variables, outer);
                CurrentScope = inner;
                foreach (var guard in guards)
                    Assume(guard);

                foreach (var condition in node.Requires)
                    AssumeWellFormed(condition, CurrentScope);

                Visit(node.Body);
                foreach (var condition in node.Ensures)
                {
                    CheckWellFormed(condition, CurrentScope, CurrentContext);
                    CheckAssertion(condition, VerificationDiagnostic.PostconditionMightNotHold);
                }
            });
            CurrentScope = outer;

            var (result, variables, conditions) = _logic.BindVariables(node.Variables, CurrentScope);
            var conclusion = Expr.Implies(
                Expr.And([.. conditions, .. node.Requires.Select(r => _logic.Translate(r, result))]),
                Expr.And(node.Ensures.Select(e => _logic.Translate(e, result))));
            Assume(Expr.ForAll(variables, conclusion, TriggerFinder.Find(variables, conclusion)));
        }

        #endregion
    }
}
