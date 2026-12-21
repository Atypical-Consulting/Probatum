// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>The page that <c>coverage-report.cs</c> writes from the data of the compiler.</summary>
public sealed class CoveragePageTests
{
    private const string Source = """
        public closed record Signal
        {
            public sealed record NotReady(int MissingDays) : Signal;
            public sealed record Ready : Signal;
        }

        public static class Indicator
        {
            public static pure Signal At(int day)
                requires 0 <= day
                ensures result is Signal.NotReady <==> day < 10
                => day < 10 ? new Signal.NotReady(10 - day) : new Signal.Ready();

            public static (int, int, int) Three(int a)
                ensures result.Item1 == a
                => (a, 7, 8);

            public static string Text()
                ensures result != null
                => "<script>alert(1)</script>";

            public static pure int Definition(int a) => a;

            [NotVerified]
            public static int Trusted(int a)
                ensures result == a
                => a;

            public static lemma void Admitted(int a)
                ensures a * a >= 0
            {
                assume a * a >= 0;
            }
        }

        contracts for Console
        {
            static void Beep();
        }
        """;

    [Fact]
    public async Task ShowsTheGapsAndWhatIsTrusted()
    {
        var project = Directory.CreateTempSubdirectory("probatum-").FullName;
        var data = Path.Combine(project, "data");
        await File.WriteAllTextAsync(Path.Combine(project, "Indicator.cs"), Source, TestContext.Current.CancellationToken);
        var compilation = AcceptanceSuite.CreateCompilation(
            "Page", [(Path.Combine(project, "Indicator.cs"), SourceText.From(Source, System.Text.Encoding.UTF8))], [], [new("contractsCoverage", data)]);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));

        var page = await WritePage(data, project);

        // The gaps are in their source, and the member that has the most of them comes first.
        Assert.Contains("""<span class="missing" title="not described by any contract">10 - day</span>""", page);
        var gaps = GetSection(page, "Values that no contract describes");
        Assert.True(gaps.IndexOf("Indicator.Three(int)", StringComparison.Ordinal) < gaps.IndexOf("Indicator.At(int)", StringComparison.Ordinal), gaps);
        Assert.Contains("""<a href="#Indicator.cs%3A9">Indicator.cs:9</a>""", gaps);
        Assert.Contains("""<span id="Indicator.cs:9">""", page);

        var trusted = GetSection(page, "What the proofs rely on");
        Assert.Contains("Indicator.Trusted(int)", trusted);
        Assert.Contains("<code>Console</code>", trusted);
        Assert.Contains("assume: a fact without proof</td><td><a href=\"#Indicator.cs%3A32\">", trusted);
        Assert.Contains("Indicator.Definition(int)", GetSection(page, "Definitions to read"));

        // The program is text, never a part of the page.
        Assert.DoesNotContain("<script", page);
        Assert.Contains("&lt;script&gt;alert(1)", page);

        // The data of a member that no longer exists are older than the last page.
        foreach (var file in Directory.GetFiles(data, "*.json"))
        {
            if (!file.Contains("Three", StringComparison.Ordinal))
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        }

        Assert.DoesNotContain("Indicator.Three(int)", GetSection(await WritePage(data, project), "Values that no contract describes"));
    }

    private static string GetSection(string page, string title) => page.Split($"<h2>{title}</h2>")[1].Split("<h2>")[0];

    private static async Task<string> WritePage(string data, string project)
    {
        var repository = AcceptanceSuite.SolverPath.Split("artifacts")[0];
        var start = new ProcessStartInfo("dotnet", ["run", "--file", Path.Combine(repository, "src", "Verifier", "coverage-report.cs"), "--", data, project, "Page"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = repository,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(process.ExitCode == 0, await output + error);
        return await File.ReadAllTextAsync(Path.Combine(data, "index.html"), TestContext.Current.CancellationToken);
    }
}
