// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>The report of the values that no contract describes.</summary>
public sealed class CoverageTests
{
    private const string Feature = "contractsCoverage";
    private const string FileName = "coverage.cs";

    private static AcceptanceSuite CreateSuite(string output)
        => new(Path.Combine(AppContext.BaseDirectory, "Coverage"), [FileName], [new(Feature, output)]);

    private static string CreateFolder() => Directory.CreateTempSubdirectory("probatum-").FullName;

    [Fact]
    public void ReportsTheValuesThatNoContractDescribes()
    {
        var result = CreateSuite(CreateFolder()).Run(FileName);
        Assert.True(result.Passed, result.Describe());
    }

    [Fact]
    public void WritesTheStateOfEachValue()
    {
        var folder = CreateFolder();
        CreateSuite(folder).Run(FileName);

        Assert.Equal(("analyzed", "18:True,18:False,19:True,19:False,19:False"), Read("Components.Forgotten-int--int-"));
        Assert.Equal(("analyzed", "48:True,49:True"), Read("Assignments.Described-int-"));
        Assert.Equal(("noContract", ""), Read("Assignments.NoPostcondition-int-"));
        Assert.Equal(2, Directory.GetFiles(folder, "Amount.operator*").Length);

        (string? State, string Values) Read(string member)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(folder, member + ".*.json"))));
            var root = document.RootElement;
            Assert.Equal(FileName, root.GetProperty("path").GetString());
            return (root.GetProperty("state").GetString(), string.Join(",", root.GetProperty("values").EnumerateArray().Select(v => $"{v.GetProperty("line")}:{v.GetProperty("isUsed")}")));
        }
    }

    /// <summary>The report must not have any influence on the proofs: the solver receives the same questions, and the errors are the same.</summary>
    [Fact]
    public async Task ProofsAreTheSameWithTheReport()
    {
        var withoutReport = Task.Run(() => Run([]));
        var actual = Run([new(Feature, CreateFolder())]);
        var expected = await withoutReport;
        Assert.NotEmpty(expected.Scripts);
        Assert.Equal(expected.Scripts, actual.Scripts);
        Assert.Equal(expected.Diagnostics, actual.Diagnostics);

        static (string[] Scripts, string[] Diagnostics) Run(KeyValuePair<string, string>[] features)
        {
            var folder = CreateFolder();
            var suite = new AcceptanceSuite([.. features, new("contractsDumpSmt", folder)]);
            var trees = suite.Compilation.SyntaxTrees.Where(t => AcceptanceSuite.FileNames.Contains(t.FilePath));
            // Not in parallel: several files prove the same type, and write its script.
            var diagnostics = trees.SelectMany(t => AcceptanceSuite.GetDiagnostics(suite.Compilation, t)).Select(d => d.Diagnostic.ToString())
                .Where(d => !d.Contains("FV0051", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
            return ([.. Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal).Select(f => Path.GetFileName(f) + "\n" + File.ReadAllText(f))], diagnostics);
        }
    }
}
