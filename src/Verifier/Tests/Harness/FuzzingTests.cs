// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>An editor gives unfinished programs to the compiler: it must find errors, and never fail.</summary>
public sealed class FuzzingTests
{
    private static readonly int s_editsPerFile = int.TryParse(Environment.GetEnvironmentVariable("PROBATUM_FUZZING"), out var count) ? count : 8;

    [Fact]
    public void EditedProgramsDoNotCrash()
    {
        var compilation = new AcceptanceSuite().Compilation;
        var tokens = compilation.SyntaxTrees.SelectMany(t => t.GetRoot().DescendantTokens()).Select(t => t.Text).Where(t => t.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
        var failures = new ConcurrentBag<string>();
        var work = AcceptanceSuite.FileNames.SelectMany(file => Enumerable.Range(0, s_editsPerFile).Select(seed => (File: file, Seed: seed)));
        Parallel.ForEach(work, new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken }, item =>
        {
            var tree = compilation.SyntaxTrees.Single(t => t.FilePath == item.File);
            var text = tree.GetText();
            var random = new Random(item.Seed);
            var places = tree.GetRoot().DescendantTokens().Where(t => t.Span.Length > 0).ToList();
            var edits = Enumerable.Range(0, random.Next(1, 4)).Select(_ => places[random.Next(places.Count)]).Distinct()
                .Select(place => new TextChange(place.Span, random.Next(4) switch
                {
                    0 => "",
                    1 => $"{place.Text} {place.Text}",
                    2 => places[random.Next(places.Count)].Text,
                    _ => tokens[random.Next(tokens.Count)],
                })).OrderBy(c => c.Span.Start).ToList();
            var edited = text.WithChanges(edits);
            try
            {
                var changed = tree.WithChangedText(edited);
                Assert.Equal(edited.ToString(), changed.GetRoot().ToFullString());
                AcceptanceSuite.GetDiagnostics(compilation.ReplaceSyntaxTree(tree, changed), changed);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add($"{item.File} (seed {item.Seed}): {string.Join(", ", edits)}{Environment.NewLine}{exception}");
            }
        });

        Assert.True(failures.IsEmpty, string.Join(Environment.NewLine, failures.Order(StringComparer.Ordinal)));
    }
}
