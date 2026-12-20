// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Verifier.Acceptance;

public sealed class AcceptanceTests
{
    private static readonly Lazy<AcceptanceSuite> s_suite = new(() => new AcceptanceSuite());

    /// <summary>For each file, on the machines of the continuous integration.</summary>
    private static readonly TimeSpan s_budget = TimeSpan.FromSeconds(10);

    public static TheoryData<string> FileNames => [.. AcceptanceSuite.FileNames];

    [Fact]
    public void SuiteIsComplete()
    {
        Assert.Equal(24, AcceptanceSuite.FileNames.Length);
        Assert.Empty(AcceptanceSuite.ExpectedFailures.Except(AcceptanceSuite.FileNames));
    }

    [Theory, MemberData(nameof(FileNames))]
    public void Parses(string fileName)
    {
        var tree = s_suite.Value.Compilation.SyntaxTrees.Single(t => t.FilePath == fileName);
        var syntaxErrors = ExpectedDiagnostic.ReadMarkers(fileName, tree.GetText()).Count(d => d.Name == "ContractSyntaxError");

        Assert.Equal(AcceptanceSuite.ReadCase(fileName).ToString(), tree.GetRoot().ToFullString());
        Assert.True(syntaxErrors == tree.GetDiagnostics().Count(), string.Join(Environment.NewLine, tree.GetDiagnostics()));
    }

    [Theory, MemberData(nameof(FileNames))]
    public void MatchesMarkers(string fileName)
    {
        var result = s_suite.Value.Run(fileName);
        if (AcceptanceSuite.ExpectedFailures.Contains(fileName))
            Assert.False(result.Passed, $"{fileName} passes: remove it from expected-failures.txt");
        else
            Assert.True(result.Passed, result.Describe());

        Assert.True(result.Duration < s_budget, $"{fileName} takes {result.Duration.TotalSeconds:0.0} s");
    }
}
