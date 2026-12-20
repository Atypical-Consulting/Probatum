// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.CodeAnalysis.PooledObjects;
using Roslyn.Utilities;

namespace Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax
{
    using Microsoft.CodeAnalysis.Syntax.InternalSyntax;

    // Parsing of contracts and ghost code (docs/contracts/SPEC.md). Everything here is gated by AreContractsEnabled, so
    // the parser behaves exactly as before when the feature is off.
    internal partial class LanguageParser
    {
        private enum ContractClauseContext
        {
            Signature,
            Loop,
            ForEachLoop,
            ForAllStatement,
        }

        private bool? _areContractsEnabled;

        /// <summary>
        /// True while parsing the expression of a clause or of a proof statement. In that context, <c>identifier =&gt;</c>
        /// is never a lambda, <c>old</c> is a keyword, and a clause keyword ends a pattern instead of naming a variable.
        /// </summary>
        private bool _isInContractExpression;

        /// <summary>
        /// True while parsing the variable of a <c>foreach</c>, where <c>in</c> is a separator and not the membership operator.
        /// </summary>
        private bool _isInForEachVariable;

        /// <summary>
        /// Index of the last token that cannot be the whole left operand of <c>in</c>, because it starts an expression
        /// statement or the initializer of a variable whose '=' is missing.
        /// </summary>
        private int _membershipDisabledStart = -1;

        private bool AreContractsEnabled
            => _areContractsEnabled ??= IsFeatureEnabled(MessageID.IDS_FeatureContracts);

        /// <summary>
        /// Maps an identifier token to the contract keyword it spells. The lexer does not classify these words, because
        /// many of them ('count', 'min', 'result'...) are common identifiers.
        /// </summary>
        private SyntaxKind GetContractKeywordKind(SyntaxToken token)
        {
            if (token.Kind != SyntaxKind.IdentifierToken || !AreContractsEnabled)
                return SyntaxKind.None;

            // Text, not ValueText: '@assert' is always an identifier.
            return token.Text switch
            {
                "requires" => SyntaxKind.RequiresKeyword,
                "ensures" => SyntaxKind.EnsuresKeyword,
                "modifies" => SyntaxKind.ModifiesKeyword,
                "reads" => SyntaxKind.ReadsKeyword,
                "decreases" => SyntaxKind.DecreasesKeyword,
                "throws" => SyntaxKind.ThrowsKeyword,
                "otherwise" => SyntaxKind.OtherwiseKeyword,
                "invariant" => SyntaxKind.InvariantKeyword,
                "pure" => SyntaxKind.PureKeyword,
                "ghost" => SyntaxKind.GhostKeyword,
                "lemma" => SyntaxKind.LemmaKeyword,
                "opaque" => SyntaxKind.OpaqueKeyword,
                "owned" => SyntaxKind.OwnedKeyword,
                "assert" => SyntaxKind.AssertKeyword,
                "assume" => SyntaxKind.AssumeKeyword,
                "reveal" => SyntaxKind.RevealKeyword,
                "calc" => SyntaxKind.CalcKeyword,
                "forall" => SyntaxKind.ForAllKeyword,
                "exists" => SyntaxKind.ExistsKeyword,
                "sum" => SyntaxKind.SumKeyword,
                "count" => SyntaxKind.CountKeyword,
                "min" => SyntaxKind.MinKeyword,
                "max" => SyntaxKind.MaxKeyword,
                "old" => SyntaxKind.OldKeyword,
                "trigger" => SyntaxKind.TriggerKeyword,
                "index" => SyntaxKind.IndexKeyword,
                "contracts" => SyntaxKind.ContractsKeyword,
                _ => SyntaxKind.None,
            };
        }

        private SyntaxToken EatContractKeyword(SyntaxKind kind)
        {
            if (GetContractKeywordKind(this.CurrentToken) != kind)
                return this.CreateMissingToken(kind, this.CurrentToken.Kind);

            var token = this.EatToken();
            var keyword = SyntaxFactory.Token(token.LeadingTrivia.Node, kind, token.TrailingTrivia.Node);
            return token.GetDiagnostics() is { Length: > 0 } diagnostics
                ? keyword.WithDiagnosticsGreen(diagnostics)
                : keyword;
        }

        #region Modifiers

        private static bool IsContractModifier(SyntaxKind kind)
            => kind is SyntaxKind.PureKeyword or SyntaxKind.GhostKeyword or SyntaxKind.LemmaKeyword or SyntaxKind.OpaqueKeyword or SyntaxKind.OwnedKeyword;

        private bool TryParseContractModifier(SyntaxListBuilder modifiers, bool parsingStatementNotDeclaration)
        {
            var kind = GetContractKeywordKind(this.CurrentToken);
            if (!IsContractModifier(kind) || !this.ShouldContextualKeywordBeTreatedAsModifier(parsingStatementNotDeclaration))
                return false;

            modifiers.Add(this.EatContractKeyword(kind));
            return true;
        }

        /// <summary>
        /// Recognizes <c>pure Func&lt;T, R&gt; f</c> in a parameter list.
        /// </summary>
        private bool IsPureParameterModifier()
        {
            if (GetContractKeywordKind(this.CurrentToken) != SyntaxKind.PureKeyword)
                return false;

            using var _ = this.GetDisposableResetPoint(resetOnDispose: true);
            this.EatToken();
            return this.ScanType() != ScanTypeFlags.NotType && this.CurrentToken.Kind == SyntaxKind.IdentifierToken;
        }

        #endregion

        #region Clauses

        private static bool IsContractClauseKeyword(SyntaxKind kind)
            => kind is SyntaxKind.RequiresKeyword or SyntaxKind.EnsuresKeyword or SyntaxKind.ModifiesKeyword or SyntaxKind.ReadsKeyword
                or SyntaxKind.DecreasesKeyword or SyntaxKind.ThrowsKeyword or SyntaxKind.InvariantKeyword;

        private static bool IsClauseAllowed(SyntaxKind kind, ContractClauseContext context)
            => context switch
            {
                ContractClauseContext.Signature => kind is not (SyntaxKind.InvariantKeyword or SyntaxKind.GhostKeyword),
                ContractClauseContext.Loop => kind is SyntaxKind.InvariantKeyword or SyntaxKind.DecreasesKeyword or SyntaxKind.ModifiesKeyword,
                ContractClauseContext.ForEachLoop => kind is SyntaxKind.InvariantKeyword or SyntaxKind.DecreasesKeyword or SyntaxKind.ModifiesKeyword or SyntaxKind.GhostKeyword,
                ContractClauseContext.ForAllStatement => kind is SyntaxKind.EnsuresKeyword,
                _ => throw ExceptionUtilities.UnexpectedValue(context),
            };

        private bool IsStartOfContractClause(ContractClauseContext context)
        {
            var kind = GetContractKeywordKind(this.CurrentToken);
            if (kind == SyntaxKind.GhostKeyword)
            {
                return GetContractKeywordKind(this.PeekToken(1)) == SyntaxKind.IndexKeyword
                    && this.PeekToken(2).Kind == SyntaxKind.IdentifierToken;
            }

            if (!IsContractClauseKeyword(kind))
                return false;

            // No identifier can follow a signature in C#, but a loop header is followed by a statement, which may well
            // start with a variable or a method named 'invariant'.
            return context is ContractClauseContext.Signature or ContractClauseContext.ForAllStatement
                || kind == SyntaxKind.DecreasesKeyword && this.PeekToken(1).Kind == SyntaxKind.AsteriskToken
                || this.IsContractKeywordFollowedByCondition();
        }

        private SyntaxList<ContractClauseSyntax> ParseContractClauses(ContractClauseContext context)
        {
            if (!AreContractsEnabled || !this.IsStartOfContractClause(context))
                return default;

            var clauses = _pool.Allocate<ContractClauseSyntax>();
            do
            {
                var kind = GetContractKeywordKind(this.CurrentToken);
                var clause = this.ParseContractClause(kind);
                if (!IsClauseAllowed(kind, context))
                    clause = this.AddErrorToFirstToken(clause, ErrorCode.ERR_ContractSyntaxError, $"'{SyntaxFacts.GetText(kind)}' is not allowed here");

                clauses.Add(clause);
            }
            while (this.IsStartOfContractClause(context));

            return _pool.ToListAndFree(clauses);
        }

        private ContractClauseSyntax ParseContractClause(SyntaxKind kind)
        {
            switch (kind)
            {
                case SyntaxKind.RequiresKeyword:
                    return _syntaxFactory.RequiresClause(
                        this.EatContractKeyword(kind),
                        this.ParseContractExpression(),
                        GetContractKeywordKind(this.CurrentToken) == SyntaxKind.OtherwiseKeyword ? this.ParseOtherwiseClause() : null);

                case SyntaxKind.EnsuresKeyword:
                    return this.ParseEnsuresClause();

                case SyntaxKind.ModifiesKeyword:
                    return _syntaxFactory.FrameClause(SyntaxKind.ModifiesClause, this.EatContractKeyword(kind), this.ParseContractExpressionList());

                case SyntaxKind.ReadsKeyword:
                    return _syntaxFactory.FrameClause(SyntaxKind.ReadsClause, this.EatContractKeyword(kind), this.ParseContractExpressionList());

                case SyntaxKind.DecreasesKeyword:
                    var decreases = this.EatContractKeyword(kind);
                    return this.CurrentToken.Kind == SyntaxKind.AsteriskToken
                        ? _syntaxFactory.DecreasesClause(decreases, this.EatToken(), expressions: default)
                        : _syntaxFactory.DecreasesClause(decreases, asteriskToken: null, this.ParseContractExpressionList());

                case SyntaxKind.ThrowsKeyword:
                    return _syntaxFactory.ThrowsClause(
                        this.EatContractKeyword(kind),
                        this.ParseType(),
                        GetContractKeywordKind(this.CurrentToken) == SyntaxKind.EnsuresKeyword ? this.ParseEnsuresClause() : null);

                case SyntaxKind.InvariantKeyword:
                    return _syntaxFactory.InvariantClause(this.EatContractKeyword(kind), this.ParseContractExpression());

                case SyntaxKind.GhostKeyword:
                    return _syntaxFactory.GhostIndexClause(
                        this.EatContractKeyword(SyntaxKind.GhostKeyword),
                        this.EatContractKeyword(SyntaxKind.IndexKeyword),
                        this.ParseIdentifierToken());

                default:
                    throw ExceptionUtilities.UnexpectedValue(kind);
            }
        }

        private EnsuresClauseSyntax ParseEnsuresClause()
            => _syntaxFactory.EnsuresClause(this.EatContractKeyword(SyntaxKind.EnsuresKeyword), this.ParseContractExpression());

        private OtherwiseClauseSyntax ParseOtherwiseClause()
        {
            var otherwise = this.EatContractKeyword(SyntaxKind.OtherwiseKeyword);
            if (this.CurrentToken.Kind == SyntaxKind.IdentifierToken && !IsContractClauseKeyword(GetContractKeywordKind(this.CurrentToken)))
                return _syntaxFactory.OtherwiseClause(otherwise, this.ParseType());

            // `otherwise 42`: skip to the end of the clause, so that the clauses and the body that follow still parse.
            TypeSyntax type = this.AddError(this.CreateMissingIdentifierName(), ErrorCode.ERR_ContractSyntaxError, "'otherwise' must be followed by an exception type");
            while (this.CurrentToken.Kind is not (SyntaxKind.OpenBraceToken or SyntaxKind.EqualsGreaterThanToken or SyntaxKind.SemicolonToken or SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken)
                && !IsContractClauseKeyword(GetContractKeywordKind(this.CurrentToken)))
            {
                type = AddTrailingSkippedSyntax(type, this.EatToken());
            }

            return _syntaxFactory.OtherwiseClause(otherwise, type);
        }

        #endregion

        #region Expressions

        private ExpressionSyntax ParseContractExpression()
        {
            var saved = _isInContractExpression;
            _isInContractExpression = true;

            // Starting above the precedence of lambdas and assignments leaves '=>' to the caller: it opens the body.
            var result = this.ParseSubExpression(Precedence.Implication);

            _isInContractExpression = saved;
            return result;
        }

        private SeparatedSyntaxList<ExpressionSyntax> ParseContractExpressionList()
        {
            var list = _pool.AllocateSeparated<ExpressionSyntax>();
            list.Add(this.ParseContractExpression());
            while (this.CurrentToken.Kind == SyntaxKind.CommaToken)
            {
                list.AddSeparator(this.EatToken());
                list.Add(this.ParseContractExpression());
            }

            return _pool.ToListAndFree(list);
        }

        /// <summary>
        /// Recognizes the operators that exist only in contracts. They are not part of <see cref="SyntaxFacts.GetBinaryExpression"/>,
        /// which public callers use without knowing whether contracts are enabled.
        /// </summary>
        private SyntaxKind GetContractBinaryExpression(SyntaxKind operatorTokenKind)
            => operatorTokenKind switch
            {
                SyntaxKind.EqualsEqualsGreaterThanToken => SyntaxKind.ImplicationExpression,
                SyntaxKind.LessThanEqualsEqualsGreaterThanToken => SyntaxKind.EquivalenceExpression,
                SyntaxKind.InKeyword when AreContractsEnabled && !_isInForEachVariable => SyntaxKind.MembershipExpression,
                _ => SyntaxKind.None,
            };

        /// <summary>
        /// Outside contracts, <c>in</c> is most often the sign of an error, whose diagnostics should not change.
        /// </summary>
        private bool CanBeLeftOperandOfMembership(ExpressionSyntax leftOperand)
            => _isInContractExpression
                || !(leftOperand.IsMissing || leftOperand.Kind == SyntaxKind.CollectionExpression || this.CurrentTokenPosition == _membershipDisabledStart + 1);

        /// <summary>
        /// <c>A ? B : C ==&gt; D</c> means <c>(A ? B : C) ==&gt; D</c>, because implication binds less tightly than anything
        /// else. The branches of a conditional are parsed as complete expressions, so the implication first ends up in the
        /// last branch; this moves it out.
        /// </summary>
        private ExpressionSyntax MoveImplicationOutOfConditional(ExpressionSyntax condition, SyntaxToken questionToken, ExpressionSyntax whenTrue, SyntaxToken colonToken, ExpressionSyntax whenFalse)
        {
            if (whenFalse.Kind is not (SyntaxKind.ImplicationExpression or SyntaxKind.EquivalenceExpression))
                return _syntaxFactory.ConditionalExpression(condition, questionToken, whenTrue, colonToken, whenFalse);

            // Iterative on purpose: a long chain must not overflow the stack.
            var pending = ArrayBuilder<BinaryExpressionSyntax>.GetInstance();
            while (whenFalse is BinaryExpressionSyntax { Kind: SyntaxKind.ImplicationExpression or SyntaxKind.EquivalenceExpression } binary)
            {
                pending.Push(binary);
                whenFalse = binary.Left;
            }

            ExpressionSyntax result = _syntaxFactory.ConditionalExpression(condition, questionToken, whenTrue, colonToken, whenFalse);
            while (pending.Count > 0)
            {
                var binary = pending.Pop();
                var moved = _syntaxFactory.BinaryExpression(binary.Kind, result, binary.OperatorToken, binary.Right);
                result = binary.GetDiagnostics() is { Length: > 0 } diagnostics ? moved.WithDiagnosticsGreen(diagnostics) : moved;
            }

            pending.Free();
            return result;
        }

        private static bool IsQuantifierKeyword(SyntaxKind kind)
            => kind is SyntaxKind.ForAllKeyword or SyntaxKind.ExistsKeyword or SyntaxKind.SumKeyword or SyntaxKind.CountKeyword or SyntaxKind.MinKeyword or SyntaxKind.MaxKeyword;

        private static SyntaxKind GetQuantifierExpressionKind(SyntaxKind keyword)
            => keyword switch
            {
                SyntaxKind.ForAllKeyword => SyntaxKind.ForAllExpression,
                SyntaxKind.ExistsKeyword => SyntaxKind.ExistsExpression,
                SyntaxKind.SumKeyword => SyntaxKind.SumExpression,
                SyntaxKind.CountKeyword => SyntaxKind.CountExpression,
                SyntaxKind.MinKeyword => SyntaxKind.MinExpression,
                SyntaxKind.MaxKeyword => SyntaxKind.MaxExpression,
                _ => throw ExceptionUtilities.UnexpectedValue(keyword),
            };

        /// <summary>
        /// Recognizes <c>forall k in</c> and <c>forall integer x =&gt;</c>. No C# expression starts with two consecutive
        /// identifiers, so variables named 'sum' or 'count' are not affected.
        /// </summary>
        private bool IsStartOfQuantifier()
        {
            if (_isInForEachVariable || !IsQuantifierKeyword(GetContractKeywordKind(this.CurrentToken)))
                return false;

            if (this.PeekToken(1).Kind == SyntaxKind.IdentifierToken && this.PeekToken(2).Kind == SyntaxKind.InKeyword)
                return true;

            using var _ = this.GetDisposableResetPoint(resetOnDispose: true);
            this.EatToken();
            return this.ScanType() != ScanTypeFlags.NotType
                && this.CurrentToken.Kind == SyntaxKind.IdentifierToken
                && this.PeekToken(1).Kind is SyntaxKind.InKeyword or SyntaxKind.EqualsGreaterThanToken or SyntaxKind.CommaToken or SyntaxKind.OpenBracketToken;
        }

        private QuantifierExpressionSyntax ParseQuantifierExpression()
        {
            var keywordKind = GetContractKeywordKind(this.CurrentToken);
            var keyword = this.EatContractKeyword(keywordKind);
            var variables = this.ParseQuantifierVariables();

            var triggers = default(SyntaxListBuilder<TriggerClauseSyntax>);
            while (this.IsStartOfTrigger())
            {
                if (triggers.IsNull)
                    triggers = _pool.Allocate<TriggerClauseSyntax>();

                triggers.Add(_syntaxFactory.TriggerClause(
                    this.EatToken(SyntaxKind.OpenBracketToken),
                    this.EatContractKeyword(SyntaxKind.TriggerKeyword),
                    this.ParseContractExpressionList(),
                    this.EatToken(SyntaxKind.CloseBracketToken)));
            }

            return _syntaxFactory.QuantifierExpression(
                GetQuantifierExpressionKind(keywordKind),
                keyword,
                variables,
                _pool.ToListAndFree(triggers),
                this.EatToken(SyntaxKind.EqualsGreaterThanToken),
                this.ParseSubExpression(Precedence.Implication));
        }

        private SeparatedSyntaxList<QuantifierVariableSyntax> ParseQuantifierVariables()
        {
            var variables = _pool.AllocateSeparated<QuantifierVariableSyntax>();
            variables.Add(parseVariable());
            while (this.CurrentToken.Kind == SyntaxKind.CommaToken)
            {
                variables.AddSeparator(this.EatToken());
                variables.Add(parseVariable());
            }

            return _pool.ToListAndFree(variables);

            QuantifierVariableSyntax parseVariable()
            {
                var isTyped = this.PeekToken(1).Kind is not (SyntaxKind.InKeyword or SyntaxKind.EqualsGreaterThanToken or SyntaxKind.CommaToken);
                var type = isTyped ? this.ParseType() : null;
                var identifier = this.ParseIdentifierToken();
                var inKeyword = this.TryEatToken(SyntaxKind.InKeyword);

                // The precedence keeps the arrow of `k in s => P` from turning 's' into a lambda parameter.
                var collection = inKeyword != null ? this.ParseSubExpression(Precedence.Conditional) : null;
                if (collection is BinaryExpressionSyntax && SplitRange(collection) is var (start, dots, end))
                    collection = _syntaxFactory.RangeExpression(start, dots, end);

                return _syntaxFactory.QuantifierVariable(type, identifier, inKeyword, collection);
            }
        }

        /// <summary>
        /// In C#, <c>0..n + 1</c> means <c>(0..n) + 1</c>, which is never useful. In the range of a quantifier, <c>..</c> has the
        /// lowest precedence. The tree is rebuilt around the first range that no parenthesis protects.
        /// </summary>
        private (ExpressionSyntax? Start, SyntaxToken Dots, ExpressionSyntax? End)? SplitRange(ExpressionSyntax? expression)
        {
            switch (expression)
            {
                case RangeExpressionSyntax range:
                    return (range.LeftOperand, range.OperatorToken, range.RightOperand);

                case BinaryExpressionSyntax { Kind: SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression } binary:
                    if (SplitRange(binary.Left) is var (start, dots, end) && end != null)
                        return (start, dots, _syntaxFactory.BinaryExpression(binary.Kind, end, binary.OperatorToken, binary.Right));

                    if (SplitRange(binary.Right) is var (rightStart, rightDots, rightEnd) && rightStart != null)
                        return (_syntaxFactory.BinaryExpression(binary.Kind, binary.Left, binary.OperatorToken, rightStart), rightDots, rightEnd);

                    return null;

                default:
                    return null;
            }
        }

        private bool IsStartOfTrigger()
            => this.CurrentToken.Kind == SyntaxKind.OpenBracketToken
                && GetContractKeywordKind(this.PeekToken(1)) == SyntaxKind.TriggerKeyword
                && this.PeekToken(2).Kind is SyntaxKind.IdentifierToken or SyntaxKind.ThisKeyword or SyntaxKind.NumericLiteralToken;

        /// <summary>
        /// Recognizes <c>old(e)</c> in a contract, and <c>old@label(e)</c> anywhere: the lexer reads '@label' as a verbatim
        /// identifier, and two consecutive identifiers followed by '(' are not a C# expression.
        /// </summary>
        private bool IsStartOfOldExpression()
        {
            if (GetContractKeywordKind(this.CurrentToken) != SyntaxKind.OldKeyword)
                return false;

            var next = this.PeekToken(1);
            return next.Kind == SyntaxKind.OpenParenToken
                ? _isInContractExpression
                : next.Kind == SyntaxKind.IdentifierToken
                    && next.Text.StartsWith("@", System.StringComparison.Ordinal)
                    && NoTriviaBetween(this.CurrentToken, next)
                    && this.PeekToken(2).Kind == SyntaxKind.OpenParenToken;
        }

        private OldExpressionSyntax ParseOldExpression()
        {
            var old = this.EatContractKeyword(SyntaxKind.OldKeyword);
            var label = this.CurrentToken.Kind == SyntaxKind.IdentifierToken ? this.EatToken() : null;
            return _syntaxFactory.OldExpression(
                old,
                label,
                this.EatToken(SyntaxKind.OpenParenToken),
                this.ParseSubExpression(Precedence.Expression),
                this.EatToken(SyntaxKind.CloseParenToken));
        }

        /// <summary>
        /// In a contract, <c>t is Tree.Node ensures ...</c> starts a new clause instead of declaring a variable named 'ensures'.
        /// </summary>
        private bool IsContractExpressionTerminator()
        {
            if (!_isInContractExpression)
                return false;

            var kind = GetContractKeywordKind(this.CurrentToken);
            return IsContractClauseKeyword(kind)
                || kind == SyntaxKind.OtherwiseKeyword
                || this.CurrentToken.ContextualKind == SyntaxKind.ByKeyword && this.PeekToken(1).Kind == SyntaxKind.OpenBraceToken;
        }

        #endregion

        #region Statements

        private StatementSyntax? TryParseContractStatement(SyntaxList<AttributeListSyntax> attributes)
        {
            switch (GetContractKeywordKind(this.CurrentToken))
            {
                case SyntaxKind.AssertKeyword when this.IsContractKeywordFollowedByCondition():
                    var assertKeyword = this.EatContractKeyword(SyntaxKind.AssertKeyword);
                    var condition = this.ParseContractExpression();
                    return this.CurrentToken.ContextualKind == SyntaxKind.ByKeyword
                        ? _syntaxFactory.AssertStatement(attributes, assertKeyword, condition, this.EatContextualToken(SyntaxKind.ByKeyword), this.ParseProofBlock(), semicolonToken: null)
                        : _syntaxFactory.AssertStatement(attributes, assertKeyword, condition, byKeyword: null, proof: null, this.EatToken(SyntaxKind.SemicolonToken));

                case SyntaxKind.AssumeKeyword when this.IsContractKeywordFollowedByCondition():
                    return _syntaxFactory.AssumeStatement(
                        attributes,
                        this.EatContractKeyword(SyntaxKind.AssumeKeyword),
                        this.ParseContractExpression(),
                        this.EatToken(SyntaxKind.SemicolonToken));

                case SyntaxKind.RevealKeyword when this.IsStartOfReveal():
                    return _syntaxFactory.RevealStatement(
                        attributes,
                        this.EatContractKeyword(SyntaxKind.RevealKeyword),
                        this.ParseContractExpression(),
                        this.EatToken(SyntaxKind.SemicolonToken));

                case SyntaxKind.CalcKeyword when this.PeekToken(1).Kind == SyntaxKind.OpenBraceToken:
                    return this.ParseCalcStatement(attributes);

                case SyntaxKind.ForAllKeyword when this.IsStartOfQuantifier():
                    return _syntaxFactory.ForAllStatement(
                        attributes,
                        this.EatContractKeyword(SyntaxKind.ForAllKeyword),
                        this.ParseQuantifierVariables(),
                        this.ParseContractClauses(ContractClauseContext.ForAllStatement),
                        this.ParseProofBlock());

                case SyntaxKind.GhostKeyword when this.ShouldContextualKeywordBeTreatedAsModifier(parsingStatementNotDeclaration: true):
                    var saved = _isInContractExpression;
                    _isInContractExpression = true;
                    var declaration = this.ParseLocalDeclarationStatement(attributes);
                    _isInContractExpression = saved;
                    return declaration;

                default:
                    return null;
            }
        }

        private BlockSyntax ParseProofBlock()
        {
            if (this.CurrentToken.Kind == SyntaxKind.OpenBraceToken)
                return this.ParseBlock(attributes: default);

            // Do not let a missing block swallow the statements that follow.
            return _syntaxFactory.Block(
                attributeLists: default,
                this.EatToken(SyntaxKind.OpenBraceToken),
                statements: default,
                SyntaxFactory.MissingToken(SyntaxKind.CloseBraceToken));
        }

        /// <summary>
        /// Decides whether a word such as 'assert' or 'invariant', in a position where a statement may start, is a keyword
        /// followed by a condition or an ordinary identifier. Valid C# statements keep their meaning: in particular
        /// <c>assert(x);</c> remains an invocation, which the binder reinterprets when no such method is visible.
        /// </summary>
        private bool IsContractKeywordFollowedByCondition()
        {
            switch (this.PeekToken(1).Kind)
            {
                case SyntaxKind.DotToken:
                case SyntaxKind.ColonToken:
                case SyntaxKind.ColonColonToken:
                case SyntaxKind.CommaToken:
                case SyntaxKind.SemicolonToken:
                case SyntaxKind.CloseParenToken:
                case SyntaxKind.CloseBraceToken:
                case SyntaxKind.EndOfFileToken:
                case SyntaxKind.LessThanToken:
                case SyntaxKind.QuestionToken:
                case SyntaxKind.AsteriskToken:
                case SyntaxKind.PlusPlusToken:
                case SyntaxKind.MinusMinusToken:
                case SyntaxKind.MinusGreaterThanToken:
                case SyntaxKind.EqualsGreaterThanToken:
                    return false;

                case SyntaxKind.IdentifierToken:
                    return this.PeekToken(2).Kind is not (SyntaxKind.EqualsToken or SyntaxKind.CommaToken);

                case SyntaxKind.ExclamationToken:
                    return this.PeekToken(2).Kind is not (SyntaxKind.DotToken or SyntaxKind.OpenBracketToken or SyntaxKind.EqualsToken);

                case SyntaxKind.OpenParenToken:
                case SyntaxKind.OpenBracketToken:
                    return !isStatementExpression();

                case var kind:
                    return !SyntaxFacts.IsAssignmentExpressionOperatorToken(kind);
            }

            bool isStatementExpression()
            {
                using var _ = this.GetDisposableResetPoint(resetOnDispose: true);
                var expression = this.ParseExpressionCore();
                return this.CurrentToken.Kind == SyntaxKind.SemicolonToken
                    && !expression.ContainsDiagnostics
                    && (SyntaxFacts.IsAssignmentExpression(expression.Kind)
                        || expression.Kind is SyntaxKind.InvocationExpression or SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression or SyntaxKind.ConditionalAccessExpression);
            }
        }

        private bool IsStartOfReveal()
        {
            // `reveal F;` or `reveal C.F;`
            var index = 1;
            while (this.PeekToken(index).Kind == SyntaxKind.IdentifierToken)
            {
                index++;
                if (this.PeekToken(index).Kind == SyntaxKind.SemicolonToken)
                    return true;

                if (this.PeekToken(index).Kind != SyntaxKind.DotToken)
                    return false;

                index++;
            }

            return false;
        }

        private CalcStatementSyntax ParseCalcStatement(SyntaxList<AttributeListSyntax> attributes)
        {
            var calc = this.EatContractKeyword(SyntaxKind.CalcKeyword);
            var openBrace = this.EatToken(SyntaxKind.OpenBraceToken);
            var first = this.ParseContractExpression();
            var semicolon = this.EatToken(SyntaxKind.SemicolonToken);

            var steps = _pool.Allocate<CalcStepSyntax>();
            while (isCalcOperator(this.CurrentToken.Kind))
            {
                steps.Add(_syntaxFactory.CalcStep(
                    this.EatToken(),
                    this.CurrentToken.Kind == SyntaxKind.OpenBraceToken ? this.ParseProofBlock() : null,
                    this.ParseContractExpression(),
                    this.EatToken(SyntaxKind.SemicolonToken)));
            }

            return _syntaxFactory.CalcStatement(attributes, calc, openBrace, first, semicolon, _pool.ToListAndFree(steps), this.EatToken(SyntaxKind.CloseBraceToken));

            static bool isCalcOperator(SyntaxKind kind)
                => kind is SyntaxKind.EqualsEqualsToken or SyntaxKind.ExclamationEqualsToken
                    or SyntaxKind.LessThanToken or SyntaxKind.LessThanEqualsToken
                    or SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanEqualsToken
                    or SyntaxKind.EqualsEqualsGreaterThanToken or SyntaxKind.LessThanEqualsEqualsGreaterThanToken;
        }

        #endregion

        #region Members

        private MemberDeclarationSyntax? TryParseContractMember(SyntaxList<AttributeListSyntax> attributes, SyntaxListBuilder modifiers, SyntaxKind parentKind)
        {
            if (this.CurrentToken.Kind != SyntaxKind.IdentifierToken || !AreContractsEnabled)
                return null;

            if (parentKind is not (SyntaxKind.CompilationUnit or SyntaxKind.NamespaceDeclaration or SyntaxKind.FileScopedNamespaceDeclaration))
            {
                return GetContractKeywordKind(this.CurrentToken) == SyntaxKind.InvariantKeyword && this.IsStartOfClassInvariant()
                    ? _syntaxFactory.InvariantDeclaration(
                        attributes,
                        modifiers.ToList(),
                        this.EatContractKeyword(SyntaxKind.InvariantKeyword),
                        this.ParseContractExpression(),
                        this.EatToken(SyntaxKind.SemicolonToken))
                    : null;
            }

            if (GetContractKeywordKind(this.CurrentToken) == SyntaxKind.ContractsKeyword && this.PeekToken(1).Kind == SyntaxKind.ForKeyword)
                return this.ParseContractsForDeclaration(attributes, modifiers);

            if (this.CurrentToken.ContextualKind == SyntaxKind.TypeKeyword && this.IsStartOfSubsetType())
            {
                return _syntaxFactory.SubsetTypeDeclaration(
                    attributes,
                    modifiers.ToList(),
                    this.EatContextualToken(SyntaxKind.TypeKeyword),
                    this.ParseIdentifierToken(),
                    this.EatToken(SyntaxKind.EqualsToken),
                    this.ParseType(),
                    this.ParseIdentifierToken(),
                    this.EatContextualToken(SyntaxKind.WhereKeyword),
                    this.ParseContractExpression(),
                    this.EatToken(SyntaxKind.SemicolonToken));
            }

            return null;
        }

        private bool IsStartOfClassInvariant()
        {
            // `invariant x = ...;`, `invariant P { ... }`, `invariant N() { ... }` and `invariant(int x) { ... }` are members that
            // use a type named 'invariant'.
            switch (this.PeekToken(1).Kind)
            {
                case SyntaxKind.DotToken:
                case SyntaxKind.ColonColonToken:
                case SyntaxKind.LessThanToken:
                case SyntaxKind.QuestionToken:
                    return false;

                case SyntaxKind.IdentifierToken when this.PeekToken(2).Kind is SyntaxKind.EqualsToken or SyntaxKind.CommaToken or SyntaxKind.OpenBraceToken or SyntaxKind.EqualsGreaterThanToken:
                    return false;

                case SyntaxKind.IdentifierToken when this.PeekToken(2).Kind == SyntaxKind.OpenParenToken:
                case SyntaxKind.OpenParenToken:
                    {
                        using var _ = this.GetDisposableResetPoint(resetOnDispose: true);
                        this.EatToken();
                        this.ParseContractExpression();
                        return this.CurrentToken.Kind == SyntaxKind.SemicolonToken;
                    }

                default:
                    return true;
            }
        }

        private bool IsStartOfSubsetType()
        {
            // `type Nat = int n where`: in C#, `type x = ...;` is the declaration of a variable, whose initializer cannot be
            // a type followed by two identifiers.
            if (this.PeekToken(1).Kind != SyntaxKind.IdentifierToken || this.PeekToken(2).Kind != SyntaxKind.EqualsToken)
                return false;

            using var _ = this.GetDisposableResetPoint(resetOnDispose: true);
            this.EatToken();
            this.EatToken();
            this.EatToken();
            return this.ScanType() != ScanTypeFlags.NotType
                && this.CurrentToken.Kind == SyntaxKind.IdentifierToken
                && this.PeekToken(1).ContextualKind == SyntaxKind.WhereKeyword;
        }

        private ContractsForDeclarationSyntax ParseContractsForDeclaration(SyntaxList<AttributeListSyntax> attributes, SyntaxListBuilder modifiers)
        {
            var contracts = this.EatContractKeyword(SyntaxKind.ContractsKeyword);
            var forKeyword = this.EatToken(SyntaxKind.ForKeyword);
            var type = this.ParseType();
            var openBrace = this.EatToken(SyntaxKind.OpenBraceToken);

            var members = _pool.Allocate<MemberDeclarationSyntax>();
            if (!openBrace.IsMissing)
            {
                while (this.CurrentToken.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                {
                    var saveTerm = _termState;
                    _termState |= TerminatorState.IsPossibleMemberStartOrStop;

                    var member = CanStartMember(this.CurrentToken.Kind) ? this.ParseMemberDeclaration(SyntaxKind.ClassDeclaration) : null;
                    if (member != null)
                        members.Add(member);
                    else
                        this.SkipBadMemberListTokens(ref openBrace, members);

                    _termState = saveTerm;
                }
            }

            return _syntaxFactory.ContractsForDeclaration(
                attributes,
                modifiers.ToList(),
                contracts,
                forKeyword,
                type,
                openBrace,
                _pool.ToListAndFree(members),
                this.EatToken(SyntaxKind.CloseBraceToken));
        }

        #endregion
    }
}
