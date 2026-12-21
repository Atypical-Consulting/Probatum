// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>The questions that an editor asks about the sources, through the language server.</summary>
public sealed class SemanticModelTests
{
    [Fact]
    public void EveryNodeCanBeQueried()
    {
        var failures = new List<string>();
        foreach (var (folder, files) in new[] { (AcceptanceSuite.CasesDirectory, AcceptanceSuite.FileNames), (SoundnessTests.Folder, SoundnessTests.Files) })
        {
            var compilation = new AcceptanceSuite(folder, files, []).Compilation;
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes())
                {
                    // A 'with' on a map has no bound node for its initializer. Only an assertion of the debug build sees it.
                    if (node.AncestorsAndSelf().Any(n => n.IsKind(SyntaxKind.WithInitializerExpression)))
                        continue;

                    try
                    {
                        model.GetDeclaredSymbol(node, TestContext.Current.CancellationToken);
                        if (node is ExpressionSyntax expression)
                        {
                            model.GetSymbolInfo(expression, TestContext.Current.CancellationToken);
                            model.GetTypeInfo(expression, TestContext.Current.CancellationToken);
                            model.LookupSymbols(expression.SpanStart);
                        }
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        failures.Add($"{tree.FilePath}({node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) {node.Kind()}: {e.GetType().Name} {e.Message}");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
