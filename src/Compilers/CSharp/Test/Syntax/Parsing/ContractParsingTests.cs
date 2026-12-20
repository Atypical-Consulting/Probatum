// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Microsoft.CodeAnalysis.CSharp.UnitTests
{
    public sealed class ContractParsingTests
    {
        private static readonly CSharpParseOptions s_enabled = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp14).WithFeatures([new("contracts", "true")]);
        private static readonly CSharpParseOptions s_disabled = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp14);

        private static CompilationUnitSyntax Parse(string text, CSharpParseOptions? options = null)
        {
            var root = SyntaxFactory.ParseCompilationUnit(text, options: options ?? s_enabled);
            Assert.Equal(text, root.ToFullString());
            return root;
        }

        private static CompilationUnitSyntax ParseValid(string text)
        {
            var root = Parse(text);
            Assert.Empty(root.GetDiagnostics());
            return root;
        }

        private static string InMethod(string statements) => $$"""class C { void M() { {{statements}} } }""";

        private static T ParseStatement<T>(string statement) where T : StatementSyntax
            => Assert.IsType<T>(ParseValid(InMethod(statement)).DescendantNodes().OfType<BlockSyntax>().First().Statements.Single());

        private static ExpressionSyntax ParseAssertion(string expression)
            => ParseStatement<AssertStatementSyntax>($"assert {expression};").Condition;

        /// <summary>Fully parenthesized form, which makes precedence and associativity visible.</summary>
        private static string Shape(ExpressionSyntax expression)
            => expression switch
            {
                BinaryExpressionSyntax b => $"({Shape(b.Left)} {b.OperatorToken.Text} {Shape(b.Right)})",
                ConditionalExpressionSyntax c => $"({Shape(c.Condition)} ? {Shape(c.WhenTrue)} : {Shape(c.WhenFalse)})",
                QuantifierExpressionSyntax q => $"[{q.Keyword.Text} {q.Variables} => {Shape(q.Body)}]",
                ParenthesizedExpressionSyntax p => Shape(p.Expression),
                _ => expression.ToString(),
            };

        [Theory]
        [InlineData("a ==> b ==> c", "(a ==> (b ==> c))")]
        [InlineData("a <==> b <==> c", "((a <==> b) <==> c)")]
        [InlineData("a ==> b <==> c ==> d", "(a ==> ((b <==> c) ==> d))")]
        [InlineData("a || b ==> c && d", "((a || b) ==> (c && d))")]
        [InlineData("a ?? b ==> c", "((a ?? b) ==> c)")]
        [InlineData("a ? b : c ==> d", "((a ? b : c) ==> d)")]
        [InlineData("a ? b : c ==> d ==> e", "((a ? b : c) ==> (d ==> e))")]
        [InlineData("a ? b : c <==> d <==> e", "(((a ? b : c) <==> d) <==> e)")]
        [InlineData("a ? b : (c ==> d)", "(a ? b : (c ==> d))")]
        [InlineData("x in s && y in t", "((x in s) && (y in t))")]
        [InlineData("x + 1 in s == b", "(((x + 1) in s) == b)")]
        [InlineData("a && forall k in s => p ==> q", "(a && [forall k in s => (p ==> q)])")]
        [InlineData("forall i in 0..n, j in 0..n => i < j ==> p", "[forall i in 0..n, j in 0..n => ((i < j) ==> p)]")]
        [InlineData("s == sum k in 0..n => a[k]", "(s == [sum k in 0..n => a[k]])")]
        [InlineData("exists integer x => x > 0", "[exists integer x => (x > 0)]")]
        [InlineData("forall k in 0..n + 1 => p", "[forall k in 0..n + 1 => p]")]
        public void Precedence(string text, string shape)
            => Assert.Equal(shape, Shape(ParseAssertion(text)));

        [Theory]
        [InlineData("0..n + 1", "0", "n + 1")]
        [InlineData("i - 1..2 * n - 1", "i - 1", "2 * n - 1")]
        [InlineData("2 * i..n", "2 * i", "n")]
        [InlineData("..n / 2", null, "n / 2")]
        [InlineData("f(0..n)..n", "f(0..n)", "n")]
        public void QuantifierRange(string text, string? start, string? end)
        {
            var quantifier = Assert.IsType<QuantifierExpressionSyntax>(ParseAssertion($"forall k in {text} => p"));
            var range = Assert.IsType<RangeExpressionSyntax>(quantifier.Variables[0].Collection);
            Assert.Equal(start, range.LeftOperand?.ToString());
            Assert.Equal(end, range.RightOperand?.ToString());
        }

        [Fact]
        public void MethodClauses()
        {
            var method = ParseValid("""
                class C
                {
                    static T M<T>(T[] a, int i) where T : notnull
                        requires 0 <= i && i < a.Length otherwise ArgumentOutOfRangeException
                        reads a, this
                        modifies a
                        decreases i, a.Length
                        ensures result == a[i]
                        throws InvalidOperationException ensures old(i) == i
                        throws E
                        => a[i];
                }
                """).DescendantNodes().OfType<MethodDeclarationSyntax>().Single();

            Assert.Equal(
                [
                    SyntaxKind.RequiresClause, SyntaxKind.ReadsClause, SyntaxKind.ModifiesClause, SyntaxKind.DecreasesClause,
                    SyntaxKind.EnsuresClause, SyntaxKind.ThrowsClause, SyntaxKind.ThrowsClause,
                ],
                method.ContractClauses.Select(c => c.Kind()));
            Assert.Equal("ArgumentOutOfRangeException", ((RequiresClauseSyntax)method.ContractClauses[0]).Otherwise!.Type.ToString());
            Assert.NotNull(((ThrowsClauseSyntax)method.ContractClauses[5]).Ensures);
            Assert.Null(((ThrowsClauseSyntax)method.ContractClauses[6]).Ensures);
            Assert.Equal("a[i]", method.ExpressionBody!.Expression.ToString());
        }

        [Theory]
        [InlineData("class C { C() : base() ensures X == 0 { } }", typeof(ConstructorDeclarationSyntax))]
        [InlineData("class C { pure int P requires x => 1; }", typeof(PropertyDeclarationSyntax))]
        [InlineData("class C { int P { get ensures result == 1; } }", typeof(AccessorDeclarationSyntax))]
        [InlineData("class C { int this[int i] requires i > 0 { get { return 1; } } }", typeof(IndexerDeclarationSyntax))]
        [InlineData("interface I { pure int M() ensures result > 0; }", typeof(MethodDeclarationSyntax))]
        public void ClausePositions(string text, Type nodeType)
        {
            var node = ParseValid(text).DescendantNodes().Single(n => n.GetType() == nodeType);
            Assert.Single(node.ChildNodes().OfType<ContractClauseSyntax>());
        }

        [Fact]
        public void ClauseConditionIsNeverALambda()
        {
            var method = ParseValid("class C { int M(int b) ensures result == b => b; }").DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            Assert.Equal("result == b", ((EnsuresClauseSyntax)method.ContractClauses.Single()).Condition.ToString());
            Assert.NotNull(method.ExpressionBody);

            ParseValid("class C { void M() requires F((x) => x) { } }");
        }

        [Fact]
        public void PatternDoesNotSwallowTheNextClause()
        {
            var method = ParseValid("class C { int M(object t) requires t is string ensures result == 0 => 0; }").DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            Assert.Equal(2, method.ContractClauses.Count);
        }

        [Fact]
        public void LoopClauses()
        {
            var loop = ParseStatement<WhileStatementSyntax>("while (i < n) invariant 0 <= i decreases n - i modifies a { i++; }");
            Assert.Equal([SyntaxKind.InvariantClause, SyntaxKind.DecreasesClause, SyntaxKind.ModifiesClause], loop.ContractClauses.Select(c => c.Kind()));

            Assert.NotNull(((DecreasesClauseSyntax)ParseStatement<WhileStatementSyntax>("while (true) decreases * { }").ContractClauses.Single()).AsteriskToken.ValueText);
            Assert.Single(ParseStatement<ForStatementSyntax>("for (;;) invariant (a) && b { }").ContractClauses);
            Assert.Equal(
                [SyntaxKind.GhostIndexClause, SyntaxKind.InvariantClause],
                ParseStatement<ForEachStatementSyntax>("foreach (var x in a) ghost index i invariant i >= 0 { }").ContractClauses.Select(c => c.Kind()));
        }

        [Fact]
        public void ProofStatements()
        {
            Assert.NotNull(ParseStatement<AssertStatementSyntax>("assert P(1) by { L(1); }").Proof);
            ParseStatement<AssumeStatementSyntax>("assume x > 0;");
            ParseStatement<AssertStatementSyntax>("assert (a) == b;");
            ParseStatement<AssertStatementSyntax>("assert [1, 2] <= a;");
            ParseStatement<AssertStatementSyntax>("assert !(4 in a);");
            ParseStatement<RevealStatementSyntax>("reveal C.F;");
            Assert.Equal(2, ParseStatement<CalcStatementSyntax>("calc { a; == b; <= { L(); } c; }").Steps.Count);
            Assert.Single(ParseStatement<ForAllStatementSyntax>("forall k in 0..n ensures P(k) { }").ContractClauses);
            Assert.Equal("ghost", ParseStatement<LocalDeclarationStatementSyntax>("ghost integer x = 0;").Modifiers.Single().Text);
        }

        [Fact]
        public void OldExpressions()
        {
            Assert.Null(Assert.IsType<OldExpressionSyntax>(ParseAssertion("old(x)")).Label.Parent);
            Assert.Equal("mid", Assert.IsType<OldExpressionSyntax>(ParseAssertion("old@mid(x)")).Label.ValueText);
        }

        [Fact]
        public void Declarations()
        {
            var root = ParseValid("""
                namespace N;
                public type Nat = int n where n >= 0;
                contracts for System.Collections.Generic.List<T>
                {
                    public ghost seq<T> Model { get; }
                    public void Add(T item) modifies this;
                }
                class C
                {
                    private readonly owned int[] items;
                    invariant items.Length > 0;
                    invariant (a) && b;
                    static opaque pure int F(pure Func<int, int> f) => 0;
                    static lemma void L() { }
                }
                """);

            Assert.Equal("Nat", root.DescendantNodes().OfType<SubsetTypeDeclarationSyntax>().Single().Identifier.Text);
            Assert.Equal(2, root.DescendantNodes().OfType<ContractsForDeclarationSyntax>().Single().Members.Count);
            Assert.Equal(2, root.DescendantNodes().OfType<InvariantDeclarationSyntax>().Count());
            Assert.Equal("pure", root.DescendantNodes().OfType<ParameterSyntax>().Single(p => p.Identifier.Text == "f").Modifiers.Single().Text);
        }

        [Fact]
        public void Triggers()
        {
            var quantifier = Assert.IsType<QuantifierExpressionSyntax>(ParseAssertion("forall integer x [trigger F(x), G(x)][trigger H(x)] => F(x) == x"));
            Assert.Equal([2, 1], quantifier.Triggers.Select(t => t.Expressions.Count));

            // The trigger is not the index of the collection.
            Assert.Single(Assert.IsType<QuantifierExpressionSyntax>(ParseAssertion("forall x in s [trigger F(x)] => F(x)")).Triggers);
        }

        /// <summary>Valid C# that uses the new words as identifiers has the same tree with and without contracts.</summary>
        [Theory]
        [InlineData("class C { void M() { assert(x); assume(x); reveal(x); calc(); } }")]
        [InlineData("class C { void M() { assert.X = 1; assert = 2; assert++; assert[0] = 1; assert: assert<int> y; calc z = 1; } }")]
        [InlineData("class C { void M() { invariant x = 1; while (c) invariant(x); while (c) invariant++; for (;;) decreases.M(); } }")]
        [InlineData("class C { void M() { ghost x; pure = 1; ghost(1); forall.X(); forall x = 1; } }")]
        [InlineData("class C { int requires, ensures; pure x; ghost M() { } lemma P { get; } invariant z = 1; invariant N() { } }")]
        [InlineData("class C { void M() { foreach (var sum in max) { } foreach (count x in y) { } foreach (var (min, old) in x) { } } }")]
        [InlineData("class C { object M() { return old(1) + sum * count - min[0] + max.X + (exists)x; } }")]
        [InlineData("class C { object M() { return from count in x where count > 1 select count; } }")]
        [InlineData("class C { Func<int, int> M() { return sum => sum; } }")]
        [InlineData("class C { void M(pure x, ghost y) { F(x is string ensures, out var min); } }")]
        [InlineData("class type { type x = 1; type M(type type) => type; }")]
        [InlineData("class contracts { contracts x; }")]
        public void ExistingCodeIsUnchanged(string text)
        {
            var enabled = Parse(text);
            var disabled = Parse(text, s_disabled);
            Assert.Equal(disabled.GetDiagnostics().Select(d => d.ToString()), enabled.GetDiagnostics().Select(d => d.ToString()));
            Assert.True(SyntaxFactory.AreEquivalent(disabled, enabled, topLevel: false));
        }

        [Theory]
        [InlineData("class C { void M() requires x > 0 { } }")]
        [InlineData("class C { void M() { assert x > 0; } }")]
        [InlineData("class C { bool M() => a ==> b; }")]
        [InlineData("class C { invariant x > 0; }")]
        [InlineData("type Nat = int n where n >= 0;")]
        public void NothingIsRecognizedWhenDisabled(string text)
        {
            var root = Parse(text, s_disabled);
            Assert.NotEmpty(root.GetDiagnostics());
            Assert.DoesNotContain(root.DescendantNodes(), n => n.Kind() is >= SyntaxKind.RequiresClause and <= SyntaxKind.SubsetTypeDeclaration);
        }

        [Fact]
        public void PreviewEnablesContracts()
            => Assert.Empty(Parse("class C { void M() requires x > 0 { } }", s_disabled.WithLanguageVersion(LanguageVersion.Preview)).GetDiagnostics());

        /// <summary>An incomplete contract does not prevent the members that follow from being parsed.</summary>
        [Theory]
        [InlineData("void M() requires { }")]
        [InlineData("void M() requires x > { }")]
        [InlineData("void M() requires x otherwise 42 { }")]
        [InlineData("void M() requires x otherwise { }")]
        [InlineData("void M() modifies { }")]
        [InlineData("void M() modifies a, { }")]
        [InlineData("void M() throws { }")]
        [InlineData("void M() invariant x { }")]
        [InlineData("void M() { assert x > ; }")]
        [InlineData("void M() { calc { } }")]
        [InlineData("void M() { calc { a; == ; } }")]
        [InlineData("void M() { forall k in ensures x { } }")]
        [InlineData("void M() { assert forall k in 0..n; }")]
        [InlineData("void M() { while (c) invariant { } }")]
        [InlineData("invariant ;")]
        public void Recovery(string member)
        {
            var root = Parse($$"""class C { {{member}} void Next() ensures true { } }""");
            Assert.NotEmpty(root.GetDiagnostics());

            var next = Assert.IsType<MethodDeclarationSyntax>(root.DescendantNodes().OfType<TypeDeclarationSyntax>().Single().Members.Last());
            Assert.Equal("Next", next.Identifier.Text);
            Assert.Single(next.ContractClauses);
        }

        private const string IncrementalSource = """
            type Nat = int n where n >= 0;
            class C
            {
                invariant x > 0;
                static pure int F(int a, int b)
                    requires a > 0 && b > 0
                    ensures result == a ==> b == 1
                {
                    ghost integer g = 0;
                    while (a < b)
                        invariant forall k in 0..a => s[k] <= m
                        decreases b - a
                    {
                        assert old(a) == b;
                    }
                    return a;
                }
                int requires;
            }
            """;

        /// <summary>After any one-token edit, the incremental parser gives the same tree as a full parse.</summary>
        [Fact]
        public void IncrementalParsingMatchesFullParsing()
        {
            var text = SourceText.From(IncrementalSource);
            var tree = SyntaxFactory.ParseSyntaxTree(text, s_enabled);
            Assert.Empty(tree.GetDiagnostics());

            foreach (var token in tree.GetRoot().DescendantTokens().Where(t => t.Span.Length > 0))
            {
                foreach (var replacement in new[] { "", "x", "requires", "=>", "(" })
                {
                    var edited = text.WithChanges(new TextChange(token.Span, replacement));
                    var incremental = tree.WithChangedText(edited);
                    var full = SyntaxFactory.ParseSyntaxTree(edited, s_enabled);
                    Assert.Equal(edited.ToString(), incremental.GetRoot().ToFullString());
                    Assert.Equal(full.GetDiagnostics().Select(d => d.ToString()), incremental.GetDiagnostics().Select(d => d.ToString()));
                    Assert.True(full.IsEquivalentTo(incremental), $"'{token}' -> '{replacement}' at {token.Span}");
                }
            }
        }

        /// <summary>Random token sequences never crash the parser, and the tree always gives the text back.</summary>
        [Fact]
        public void Fuzzing()
        {
            string[] words =
            [
                "requires", "ensures", "modifies", "reads", "decreases", "throws", "otherwise", "invariant", "pure", "ghost", "lemma",
                "opaque", "owned", "assert", "assume", "reveal", "calc", "forall", "exists", "sum", "count", "min", "max", "old", "old@l",
                "trigger", "index", "contracts", "for", "type", "where", "in", "by", "is", "result", "x", "y", "int", "class", "while",
                "foreach", "var", "1", "0..n", "==>", "<==>", "=>", "==", "<", ">", "(", ")", "[", "]", "{", "}", ";", ",", ".", "!", "?", ":", "*", "+",
            ];

            var random = new Random(Seed: 20261220);
            for (int i = 0; i < 4000; i++)
            {
                var sequence = string.Join(" ", Enumerable.Range(0, random.Next(1, 40)).Select(_ => words[random.Next(words.Length)]));
                Parse((i % 4) switch
                {
                    0 => sequence,
                    1 => $"class C {{ {sequence} }}",
                    2 => $"class C {{ void M() {sequence} {{ }} }}",
                    _ => InMethod(sequence),
                });
            }
        }
    }
}
