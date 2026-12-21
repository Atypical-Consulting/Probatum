// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp.FormalVerification;
using Microsoft.CodeAnalysis.PooledObjects;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp
{
    /// <summary>
    /// This portion of the binder converts the contracts, the ghost statements and the specification expressions.
    /// </summary>
    internal partial class Binder
    {
        internal virtual ContractContext ContractContext => Next?.ContractContext ?? ContractContext.None;

        /// <summary>The ghost state and the mathematical types may be used here.</summary>
        private bool AllowsGhostExpressions => (ContractContext & (ContractContext.Pure | ContractContext.Ghost)) != 0;

        /// <summary>
        /// A binder for code that is the root of its own scopes: it is not a part of the map of the enclosing member.
        /// </summary>
        internal Binder CreateContractCodeBinder(SyntaxNode root)
        {
            var codeBinder = new ExecutableCodeBinder(root, ContainingMemberOrLambda, this);
            return codeBinder.GetBinder(root) ?? codeBinder;
        }

        /// <summary>
        /// A binder for the ghost code of a body. In an iterator, <c>result</c> is the sequence of the elements that it has yielded,
        /// unless the body gives this name to something else.
        /// </summary>
        internal ContractBinder CreateGhostBinder()
            => new(this, ContractContext.Ghost | ContractContext.Old) { Iterator = ContainingMemberOrLambda is MethodSymbol method && Compilation.Contracts.IsIteratorMethod(method) ? method : null };

        #region Statements

        /// <summary>
        /// Binds a statement that the compiled code does not contain, or returns null if this is an ordinary statement.
        /// </summary>
        private BoundStatement? TryBindContractStatement(StatementSyntax node, BindingDiagnosticBag diagnostics)
        {
            switch (node)
            {
                case AssertStatementSyntax assert:
                    return BindAssert(assert, assert.Condition, assert.Proof, diagnostics);

                case AssumeStatementSyntax assume:
                    return BindAssume(assume, assume.Condition, diagnostics);

                case RevealStatementSyntax reveal:
                    return BindReveal(reveal, reveal.Function, diagnostics);

                case CalcStatementSyntax calc:
                    return BindCalc(calc, diagnostics);

                case ForAllStatementSyntax forAll:
                    return BindForAllStatement(forAll, diagnostics);

                case LocalDeclarationStatementSyntax declaration
                    when declaration.Modifiers.Any(SyntaxKind.GhostKeyword) && (ContractContext & ContractContext.Ghost) == 0:
                    // The factory of the local binders has associated the statement with its ghost context.
                    var declarationBinder = GetBinder(declaration);
                    Debug.Assert(declarationBinder is ContractBinder);
                    return new BoundContractStatement(node, new GhostStatementContent(declarationBinder.BindLocalDeclarationStatement(declaration, diagnostics)));

                case ExpressionStatementSyntax statement when Compilation.Contracts.IsEnabled:
                    if (statement.Expression is InvocationExpressionSyntax { Expression: IdentifierNameSyntax name, ArgumentList.Arguments: [{ NameColon: null, RefKindKeyword.RawKind: 0 } argument] }
                        && name.Identifier.Text is "assert" or "assume" or "reveal")
                    {
                        return BindContractKeywordInvocation(statement, name, argument.Expression, diagnostics);
                    }

                    if ((ContractContext & ContractContext.Ghost) == 0 && IsGhostStatement(statement.Expression))
                    {
                        var binder = CreateGhostBinder().CreateContractCodeBinder(statement);
                        return new BoundContractStatement(node, new GhostStatementContent(binder.BindExpressionStatement(statement, diagnostics)));
                    }

                    return null;

                default:
                    return null;
            }
        }

        /// <summary>
        /// <c>assert(x);</c> is a call when something named <c>assert</c> can be called, and a contract statement otherwise.
        /// </summary>
        private BoundStatement? BindContractKeywordInvocation(ExpressionStatementSyntax node, IdentifierNameSyntax name, ExpressionSyntax argument, BindingDiagnosticBag diagnostics)
        {
            var lookupResult = LookupResult.GetInstance();
            var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            LookupIdentifier(lookupResult, name, invoked: true, ref useSiteInfo);
            bool isShadowed = lookupResult.Kind != LookupResultKind.Empty;
            lookupResult.Free();

            if (isShadowed)
            {
                diagnostics.Add(VerificationDiagnostic.ContractKeywordShadowed, node.Location, name.Identifier.ValueText);
                return null;
            }

#if DEBUG
            AdjustIdentifierMapIfAny(name, invoked: true);
#endif
            return name.Identifier.Text switch
            {
                "assert" => BindAssert(node, argument, proof: null, diagnostics),
                "assume" => BindAssume(node, argument, diagnostics),
                _ => BindReveal(node, argument, diagnostics),
            };
        }

        /// <summary>
        /// True for an assignment to a ghost variable, and for a call to a ghost method or a lemma.
        /// The target is bound twice, which is the price of not having a keyword on these statements. The calls are filtered
        /// by name first: the cost of binding them twice would be exponential for nested lambdas.
        /// </summary>
        private bool IsGhostStatement(ExpressionSyntax expression)
        {
            var target = expression switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } increment => increment.Operand,
                PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } increment => increment.Operand,
                InvocationExpressionSyntax invocation when Compilation.Contracts.IsGhostMethodName(GetInvokedName(invocation)) => invocation,
                _ => null,
            };

            if (target is null or TupleExpressionSyntax or DeclarationExpressionSyntax)
                return false;

            var binder = CreateGhostBinder().CreateContractCodeBinder(target);
            Symbol? symbol = binder.BindExpression(target, BindingDiagnosticBag.Discarded) switch
            {
                BoundLocal local => local.LocalSymbol,
                BoundFieldAccess field => field.FieldSymbol,
                BoundPropertyAccess property => property.PropertySymbol,
                BoundCall call => call.Method,
                _ => null,
            };

            return symbol is object && Compilation.Contracts.IsDeclaredGhost(symbol);

            static string? GetInvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
            {
                SimpleNameSyntax name => name.Identifier.ValueText,
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
                _ => null,
            };
        }

        private BoundStatement BindAssert(StatementSyntax node, ExpressionSyntax condition, BlockSyntax? proof, BindingDiagnosticBag diagnostics)
        {
            var binder = CreateGhostBinder();
            return new BoundContractStatement(node, new AssertContent(
                binder.BindSpecification(condition, diagnostics),
                proof is null ? null : binder.BindProof(proof, diagnostics)));
        }

        private BoundStatement BindAssume(StatementSyntax node, ExpressionSyntax condition, BindingDiagnosticBag diagnostics)
        {
            diagnostics.Add(VerificationDiagnostic.AssumeStatement, node.Location);
            return new BoundContractStatement(node, new AssumeContent(
                CreateGhostBinder().BindSpecification(condition, diagnostics)));
        }

        private BoundStatement BindReveal(StatementSyntax node, ExpressionSyntax function, BindingDiagnosticBag diagnostics)
        {
            var binder = new ContractBinder(this, ContractContext.Ghost);
            var bound = binder.BindExpression(function, diagnostics);
            MethodSymbol? method = bound switch
            {
                BoundMethodGroup { Methods: [var single] } => single,
                BoundPropertyAccess { PropertySymbol.GetMethod: { } getter } => getter,
                _ => null,
            };

            if (method is null || (Compilation.Contracts.GetModifiers(method) & ContractModifiers.Opaque) == 0)
            {
                if (!bound.HasAnyErrors)
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, function.Location, "the name of an 'opaque' function is expected after 'reveal'");

                return new BoundBadStatement(node, [bound], hasErrors: true);
            }

            return new BoundContractStatement(node, new RevealContent(method));
        }

        private BoundStatement BindCalc(CalcStatementSyntax node, BindingDiagnosticBag diagnostics)
        {
            var binder = CreateGhostBinder();
            var first = binder.BindSpecificationValue(node.First, diagnostics);
            var steps = node.Steps.SelectAsArray(step => new BoundCalcStep(
                step.OperatorToken.Kind(),
                step.Hint is null ? null : binder.BindProof(step.Hint, diagnostics),
                binder.BindSpecificationValue(step.Expression, diagnostics)));

            return new BoundContractStatement(node, new CalcContent(first, steps));
        }

        private BoundStatement BindForAllStatement(ForAllStatementSyntax node, BindingDiagnosticBag diagnostics)
        {
            var binder = CreateGhostBinder()
                .BindQuantifierVariables(node.Variables, diagnostics, out var variables);

            var requires = ArrayBuilder<BoundExpression>.GetInstance();
            var ensures = ArrayBuilder<BoundExpression>.GetInstance();
            foreach (var clause in node.ContractClauses)
            {
                switch (clause)
                {
                    case RequiresClauseSyntax r:
                        requires.Add(binder.BindSpecification(r.Condition, diagnostics));
                        break;
                    case EnsuresClauseSyntax e:
                        ensures.Add(binder.BindSpecification(e.Condition, diagnostics));
                        break;
                }
            }

            return new BoundContractStatement(node, new ForAllStatementContent(
                variables, requires.ToImmutableAndFree(), ensures.ToImmutableAndFree(), binder.BindProof(node.Block, diagnostics)));
        }

        private BoundStatement BindProof(BlockSyntax block, BindingDiagnosticBag diagnostics)
            => CreateContractCodeBinder(block).BindStatement(block, diagnostics);

        /// <summary>
        /// Puts the clauses of a loop at the start of its body.
        /// </summary>
        internal BoundStatement AddLoopContract(StatementSyntax loop, SyntaxList<ContractClauseSyntax> clauses, BoundStatement body, BindingDiagnosticBag diagnostics)
        {
            if (clauses.Count == 0)
                return body;

            var invariants = ArrayBuilder<BoundExpression>.GetInstance();
            var decreases = ArrayBuilder<BoundExpression>.GetInstance();
            ArrayBuilder<BoundExpression>? modifies = null;
            Location? decreasesStar = null;
            LocalSymbol? ghostIndex = null;
            Binder scope = this;

            if (clauses.FirstOrDefault(c => c.IsKind(SyntaxKind.GhostIndexClause)) is { } indexClause)
            {
                // The factory of the local binders has associated the clause with the scope of its variable.
                scope = GetBinder(indexClause)!;
                // The semantic model wraps that scope to add its own flags.
                var declaring = scope;
                while (declaring.Locals.IsEmpty)
                    declaring = declaring.Next!;

                ghostIndex = declaring.Locals.Single();
            }

            var binder = scope.CreateGhostBinder();
            foreach (var clause in clauses)
            {
                switch (clause)
                {
                    case InvariantClauseSyntax invariant:
                        invariants.Add(binder.BindSpecification(invariant.Condition, diagnostics));
                        break;

                    case FrameClauseSyntax frame:
                        modifies ??= ArrayBuilder<BoundExpression>.GetInstance();
                        modifies.AddRange(frame.Expressions.Select(e => binder.BindFrame(e, diagnostics)));
                        break;

                    case DecreasesClauseSyntax { AsteriskToken.RawKind: not 0 } star:
                        decreasesStar = star.Location;
                        break;

                    case DecreasesClauseSyntax measure:
                        decreases.AddRange(measure.Expressions.Select(e => binder.BindSpecificationValue(e, diagnostics)));
                        break;
                }
            }

            var contract = new BoundContractStatement(loop, new LoopContractContent(
                invariants.ToImmutableAndFree(), modifies?.ToImmutableAndFree() ?? default, decreases.ToImmutableAndFree(), decreasesStar, ghostIndex))
            { WasCompilerGenerated = true };

            return new BoundBlock(body.Syntax, locals: [], [contract, body]) { WasCompilerGenerated = true };
        }

        #endregion

        #region Expressions

        /// <summary>Binds a condition in its own scope.</summary>
        internal BoundExpression BindSpecification(ExpressionSyntax node, BindingDiagnosticBag diagnostics)
            => CreateContractCodeBinder(node).BindBooleanExpression(node, diagnostics);

        /// <summary>Binds a value that may be a collection expression without target type, like <c>decreases n</c>.</summary>
        internal BoundExpression BindSpecificationValue(ExpressionSyntax node, BindingDiagnosticBag diagnostics)
            => CreateContractCodeBinder(node).BindRValueWithoutTargetType(node, diagnostics);

        /// <summary>Binds an element of a <c>modifies</c> or <c>reads</c> clause: an object, a set of objects, or a span.</summary>
        internal BoundExpression BindFrame(ExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            var frame = BindSpecificationValue(node, diagnostics);
            if (frame.Type is { IsReferenceType: false, TypeKind: not (TypeKind.Error or TypeKind.TypeParameter) } type && !IsSetOfObjects(type) && !Logic.IsSpan(type))
                diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, node.Location, "an object, a span or a 'set<object>' is expected");

            return frame;
        }

        private static bool IsSetOfObjects(TypeSymbol type)
            => ContractManager.GetGhostCollection(type) == GhostCollectionKind.Set
                && ((NamedTypeSymbol)type).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics[0].SpecialType == SpecialType.System_Object;

        /// <summary>
        /// Binds the variables from left to right: the range of a variable may use the previous ones.
        /// </summary>
        private Binder BindQuantifierVariables(SeparatedSyntaxList<QuantifierVariableSyntax> nodes, BindingDiagnosticBag diagnostics, out ImmutableArray<BoundQuantifierVariable> variables)
        {
            Binder binder = this;
            var builder = ArrayBuilder<BoundQuantifierVariable>.GetInstance(nodes.Count);
            foreach (var node in nodes)
            {
                var variable = binder.BindQuantifierVariable(node, diagnostics);
                builder.Add(variable);
                binder = new ContractBinder(binder, locals: [variable.Symbol]);
            }

            variables = builder.ToImmutableAndFree();
            return binder;
        }

        private BoundQuantifierVariable BindQuantifierVariable(QuantifierVariableSyntax node, BindingDiagnosticBag diagnostics)
        {
            var type = node.Type is null ? default : BindType(node.Type, diagnostics);
            BoundExpression? start = null, end = null, collection = null;

            if (node.Collection is { } collectionSyntax)
            {
                if (skipParentheses(collectionSyntax) is RangeExpressionSyntax range)
                {
                    start = bindBound(range.LeftOperand);
                    end = bindBound(range.RightOperand);
                    if (end is null)
                    {
                        diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, range.Location, "the range of a quantifier needs an upper bound");
                        end = BadExpression(range);
                    }

                    var indexType = type.HasType ? type.Type : GetIndexType(start?.Type, end.Type);
                    type = TypeWithAnnotations.Create(indexType);
                    start = start is null ? null : convertBound(start);
                    end = convertBound(end);
                }
                else
                {
                    collection = BindSpecificationValue(collectionSyntax, diagnostics);
                    var elementType = ContractManager.GetGhostElementType(collection.Type);
                    if (!elementType.HasType)
                    {
                        if (!collection.HasAnyErrors)
                            diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, collectionSyntax.Location, "a range or a mathematical collection is expected");

                        elementType = TypeWithAnnotations.Create(CreateErrorType());
                    }

                    type = type.HasType ? type : elementType;
                }
            }

            var symbol = new ContractLocalSymbol(ContractLocalKind.QuantifierVariable, ContainingMemberOrLambda!, node.Identifier.ValueText, type, node, node.Identifier);
            return new BoundQuantifierVariable(symbol, start, end, collection);

            static ExpressionSyntax skipParentheses(ExpressionSyntax expression)
            {
                while (expression is ParenthesizedExpressionSyntax parenthesized)
                    expression = parenthesized.Expression;

                return expression;
            }

            BoundExpression? bindBound(ExpressionSyntax? bound)
                => bound is null ? null : BindSpecificationValue(bound, diagnostics);

            BoundExpression convertBound(BoundExpression bound)
                => bound.HasAnyErrors ? bound : GenerateConversionForAssignment(type.Type, bound, diagnostics);
        }

        /// <summary>The smallest of <c>int</c>, <c>long</c> and <c>integer</c> that contains both bounds of a range.</summary>
        private TypeSymbol GetIndexType(TypeSymbol? start, TypeSymbol? end)
        {
            var rank = System.Math.Max(getRank(start), getRank(end));
            return rank switch
            {
                0 => Compilation.GetSpecialType(SpecialType.System_Int32),
                1 => Compilation.GetSpecialType(SpecialType.System_Int64),
                _ => Compilation.Contracts.IntegerType,
            };

            static int getRank(TypeSymbol? type) => type?.SpecialType switch
            {
                null or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 => 0,
                SpecialType.System_UInt32 or SpecialType.System_Int64 => 1,
                _ => 2,
            };
        }

        private BoundExpression BindQuantifier(QuantifierExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            var binder = BindQuantifierVariables(node.Variables, diagnostics, out var variables);
            if (ContractContext == ContractContext.None && variables.Any(v => !v.IsRange))
                diagnostics.Add(VerificationDiagnostic.QuantifierNotCompilable, node.Location);

            var triggers = node.Triggers.SelectAsArray(t => t.Expressions.SelectAsArray(e => binder.BindSpecificationValue(e, diagnostics)));
            var kind = node.Kind();
            var body = kind is SyntaxKind.ForAllExpression or SyntaxKind.ExistsExpression or SyntaxKind.CountExpression
                ? binder.BindSpecification(node.Body, diagnostics)
                : binder.BindSpecificationValue(node.Body, diagnostics);

            if (kind == SyntaxKind.SumExpression && !body.HasAnyErrors)
            {
                body = GenerateConversionForAssignment(Compilation.Contracts.IntegerType, body, diagnostics);
            }
            else if (kind is SyntaxKind.MinExpression or SyntaxKind.MaxExpression
                && body.Type is { } bodyType && !bodyType.IsErrorType() && !bodyType.IsIntegralType() && !bodyType.Equals(Compilation.Contracts.IntegerType))
            {
                diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, node.Body.Location, "an integral value is expected");
            }

            var type = kind switch
            {
                SyntaxKind.ForAllExpression or SyntaxKind.ExistsExpression => GetSpecialType(SpecialType.System_Boolean, diagnostics, node),
                SyntaxKind.SumExpression or SyntaxKind.CountExpression => Compilation.Contracts.IntegerType,
                _ => body.Type ?? CreateErrorType(),
            };

            return new BoundContractExpression(node, InUnsafeRegion, new QuantifierContent(kind, variables, triggers, body), type);
        }

        private BoundExpression BindOld(OldExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            LabelSymbol? label = null;
            if ((ContractContext & ContractContext.Old) == 0)
            {
                diagnostics.Add(VerificationDiagnostic.OldNotAllowedHere, node.Location);
            }
            else if (node.Label is { RawKind: not 0 } token)
            {
                var lookupResult = LookupResult.GetInstance();
                var useSiteInfo = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
                LookupSymbolsWithFallback(lookupResult, token.ValueText!, arity: 0, ref useSiteInfo, options: LookupOptions.LabelsOnly);
                label = lookupResult.IsMultiViable ? (LabelSymbol?)lookupResult.Symbols.First() : null;
                lookupResult.Free();

                if (label is null)
                    diagnostics.Add(VerificationDiagnostic.UnknownLabel, token.GetLocation(), token.ValueText);
            }

            var expression = BindRValueWithoutTargetType(node.Expression, diagnostics);
            return new BoundContractExpression(node, InUnsafeRegion, new OldContent(label, expression), expression.Type ?? CreateErrorType());
        }

        /// <summary>
        /// <c>A ==> B</c> is <c>!A || B</c>, with the same evaluation order and the same short circuit.
        /// </summary>
        private BoundExpression BindImplication(BinaryExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            var left = BindBooleanExpression(node.Left, diagnostics);
            var right = BindBooleanExpression(node.Right, diagnostics);
            var boolean = GetSpecialType(SpecialType.System_Boolean, diagnostics, node);
            var negation = new BoundUnaryOperator(
                node.Left, InUnsafeRegion, UnaryOperatorKind.BoolLogicalNegation, left, constantValueOpt: null, methodOpt: null, constrainedToTypeOpt: null, LookupResultKind.Viable, boolean)
            { WasCompilerGenerated = true };

            return new BoundBinaryOperator(
                node, InUnsafeRegion, BinaryOperatorKind.LogicalBoolOr, constantValueOpt: null, methodOpt: null, constrainedToTypeOpt: null, LookupResultKind.Viable, negation, right, boolean);
        }

        private BoundExpression BindEquivalence(BinaryExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            var left = BindBooleanExpression(node.Left, diagnostics);
            var right = BindBooleanExpression(node.Right, diagnostics);
            return new BoundBinaryOperator(
                node, InUnsafeRegion, BinaryOperatorKind.BoolEqual, constantValueOpt: null, methodOpt: null, constrainedToTypeOpt: null, LookupResultKind.Viable, left, right,
                GetSpecialType(SpecialType.System_Boolean, diagnostics, node));
        }

        private BoundExpression BindMembership(BinaryExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            if (!AllowsGhostExpressions)
                diagnostics.Add(VerificationDiagnostic.GhostInCompiledCode, node.OperatorToken.GetLocation(), "in");

            var collection = BindRValueWithoutTargetType(node.Right, diagnostics);
            var element = BindValue(node.Left, diagnostics, BindValueKind.RValue);
            var elementType = ContractManager.GetGhostElementType(collection.Type);
            if (elementType.HasType)
            {
                element = GenerateConversionForAssignment(elementType.Type, element, diagnostics);
            }
            else
            {
                if (!collection.HasAnyErrors)
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, node.Right.Location, "a mathematical collection is expected after 'in'");

                element = BindToTypeForErrorRecovery(element);
            }

            return new BoundContractExpression(
                node, InUnsafeRegion, new MembershipContent(element, collection), GetSpecialType(SpecialType.System_Boolean, diagnostics, node));
        }

        /// <summary>
        /// <c>a[i..j]</c> in a specification: a sequence, for an array or a span as for a sequence. Returns null for another receiver.
        /// </summary>
        private BoundExpression? TryBindSlice(ElementAccessExpressionSyntax node, BoundExpression receiver, BindingDiagnosticBag diagnostics)
        {
            if (!AllowsGhostExpressions || node.ArgumentList.Arguments is not [{ Expression: RangeExpressionSyntax range }])
                return null;

            TypeSymbol type;
            if (receiver.Type is ArrayTypeSymbol { IsSZArray: true } array)
                type = Compilation.Contracts.GetSequenceType(array.ElementTypeWithAnnotations);
            else if (Logic.IsSpan(receiver.Type))
                type = Compilation.Contracts.GetSequenceType(Logic.GetSpanElementType(receiver.Type!));
            else if (ContractManager.GetGhostCollection(receiver.Type) == GhostCollectionKind.Sequence)
                type = receiver.Type!;
            else
                return null;

            return new BoundContractExpression(
                node, InUnsafeRegion, new SliceContent(CheckValue(receiver, BindValueKind.RValue, diagnostics), bindBound(range.LeftOperand), bindBound(range.RightOperand)), type);

            BoundExpression? bindBound(ExpressionSyntax? bound)
                => bound is null ? null : GenerateConversionForAssignment(Compilation.Contracts.IntegerType, BindValue(bound, diagnostics, BindValueKind.RValue), diagnostics);
        }

        /// <summary><c>m with { [k] = v }</c>, or null when the receiver is not a mathematical map.</summary>
        private BoundExpression? TryBindMapUpdate(WithExpressionSyntax node, BindingDiagnosticBag diagnostics)
        {
            if (!AllowsGhostExpressions || node.Initializer.Expressions is not [var first, ..] || getEntry(first) is null)
                return null;

            var map = BindRValueWithoutTargetType(node.Expression, diagnostics);
            if (ContractManager.GetGhostCollection(map.Type) != GhostCollectionKind.Map)
                return null;

            var typeArguments = ((NamedTypeSymbol)map.Type!).TypeArgumentsWithAnnotationsNoUseSiteDiagnostics;
            var entries = ArrayBuilder<(BoundExpression, BoundExpression)>.GetInstance();
            foreach (var expression in node.Initializer.Expressions)
            {
                if (getEntry(expression) is var (key, value))
                    entries.Add((bindTo(typeArguments[0].Type, key), bindTo(typeArguments[1].Type, value)));
                else
                    diagnostics.Add(ErrorCode.ERR_ContractSyntaxError, expression.Location, "'[key] = value' is expected");
            }

            return new BoundContractExpression(node, InUnsafeRegion, new MapUpdateContent(map, entries.ToImmutableAndFree()), map.Type!);

            // The parser reads '[key]' as a collection expression: the standard 'with' has no element access.
            static (ExpressionSyntax Key, ExpressionSyntax Value)? getEntry(ExpressionSyntax expression)
                => expression is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: CollectionExpressionSyntax { Elements: [ExpressionElementSyntax { Expression: var key }] }, Right: var value }
                    ? (key, value)
                    : null;

            BoundExpression bindTo(TypeSymbol type, ExpressionSyntax syntax)
                => GenerateConversionForAssignment(type, BindValue(syntax, diagnostics, BindValueKind.RValue), diagnostics);
        }

        #endregion
    }
}
