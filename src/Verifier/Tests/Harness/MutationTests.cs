// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>
/// A member that is proved must not be provable after a change of its meaning: the proof would say nothing about the code.
/// </summary>
public sealed class MutationTests
{
    private sealed record Mutant(string File, string Member, int Line, TextSpan Span, string Original, string Replacement)
    {
        public bool IsKilled { get; set; }

        public override string ToString() => $"{File}({Line}) {Member}: {Original} -> {Replacement}";
    }

    /// <summary>The members without any expected diagnostic.</summary>
    private static IEnumerable<(string Name, SyntaxNode Declaration)> GetProvedMembers(string file, SyntaxTree tree)
    {
        var markers = ExpectedDiagnostic.ReadMarkers(file, tree.GetText()).Select(d => d.Line - 1).ToHashSet();
        foreach (var member in tree.GetRoot().DescendantNodes())
        {
            var name = member switch
            {
                MethodDeclarationSyntax { Body: not null } or MethodDeclarationSyntax { ExpressionBody: not null } => ((MethodDeclarationSyntax)member).Identifier.ValueText,
                ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
                PropertyDeclarationSyntax { ExpressionBody: not null } property => property.Identifier.ValueText,
                _ => null,
            };

            var lines = member.GetLocation().GetLineSpan();
            if (name is not null && member.Parent is BaseTypeDeclarationSyntax type && !Enumerable.Range(lines.StartLinePosition.Line, lines.EndLinePosition.Line - lines.StartLinePosition.Line + 1).Any(markers.Contains))
                yield return ($"{type.Identifier.ValueText}.{name}", member);
        }
    }

    private static IEnumerable<Mutant> GetMutants(string file, SyntaxTree tree)
    {
        foreach (var (member, declaration) in GetProvedMembers(file, tree))
        {
            foreach (var node in declaration.DescendantNodes())
            {
                var (changed, replacement) = node switch
                {
                    BinaryExpressionSyntax binary when Negate(binary.Kind()) is { } negated => (binary.OperatorToken.Span, negated),
                    LiteralExpressionSyntax { Token.Value: int } literal => (literal.Span, $"({literal} + 1)"),
                    RequiresClauseSyntax requires => (requires.Span, ""),
                    _ => default,
                };

                if (replacement is not null)
                    yield return new Mutant(file, member, tree.GetText().Lines.GetLinePosition(changed.Start).Line + 1, changed, Normalize(node.ToString()), replacement.Length == 0 ? "nothing" : replacement);
            }
        }

        static string Normalize(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string? Negate(SyntaxKind kind) => kind switch
    {
        SyntaxKind.EqualsExpression => "!=",
        SyntaxKind.NotEqualsExpression => "==",
        SyntaxKind.LessThanExpression => ">=",
        SyntaxKind.LessThanOrEqualExpression => ">",
        SyntaxKind.GreaterThanExpression => "<=",
        SyntaxKind.GreaterThanOrEqualExpression => "<",
        _ => null,
    };

    /// <summary>The mutations that are proved, each read and explained.</summary>
    private static readonly ImmutableArray<string> s_examined =
        [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "surviving-mutations.txt")).Where(l => l is not ("" or ['#', ..])).Order(StringComparer.Ordinal)];

    [Fact]
    public void TheProofsDependOnTheCode()
    {
        var compilation = new AcceptanceSuite().Compilation;
        var mutants = new ConcurrentBag<Mutant>();
        var work = AcceptanceSuite.FileNames.SelectMany(f => GetMutants(f, compilation.SyntaxTrees.Single(t => t.FilePath == f))).ToImmutableArray();
        var baselines = AcceptanceSuite.FileNames.ToDictionary(f => f, f => getKeys(compilation, compilation.SyntaxTrees.Single(t => t.FilePath == f)));
        Parallel.ForEach(work, new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken }, mutant =>
        {
            var tree = compilation.SyntaxTrees.Single(t => t.FilePath == mutant.File);
            var text = tree.GetText();

            // The lines stay the same.
            var replacement = mutant.Replacement == "nothing" ? new string([.. text.ToString(mutant.Span).Where(c => c is '\n')]) : mutant.Replacement;
            var changed = tree.WithChangedText(text.WithChanges(new TextChange(mutant.Span, replacement)));
            var found = getKeys(compilation.ReplaceSyntaxTree(tree, changed), changed);

            // A program that does not compile says nothing.
            if (found.Any(d => d.Name.StartsWith("CS", StringComparison.Ordinal)))
                return;

            mutant.IsKilled = !found.IsSubsetOf(baselines[mutant.File]);
            mutants.Add(mutant);
        });

        var survivors = mutants.Where(m => !m.IsKilled).Select(m => m.ToString()).Order(StringComparer.Ordinal).ToList();
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "survivors.txt"), survivors);
        Assert.Equal(s_examined, survivors);
        Assert.True(survivors.Count * 2 <= mutants.Count, $"{survivors.Count} of the {mutants.Count} mutations are proved");

        static HashSet<ExpectedDiagnostic> getKeys(CSharpCompilation compilation, SyntaxTree tree)
            => [.. AcceptanceSuite.GetDiagnostics(compilation, tree).Select(d => d.Key)];
    }
}
