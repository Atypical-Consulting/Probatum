// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Verifier.Smt;

namespace Verifier.Acceptance;

/// <summary>
/// The acceptance cases, compiled as one project with the conditions given in <c>Cases/README.md</c>.
/// </summary>
internal sealed class AcceptanceSuite
{
    private const string ImplicitUsings = """
        global using global::System;
        global using global::System.Collections.Generic;
        global using global::System.IO;
        global using global::System.Linq;
        global using global::System.Net.Http;
        global using global::System.Threading;
        global using global::System.Threading.Tasks;
        global using global::Probatum.Contracts;
        global using static global::Probatum.Contracts.ContractFunctions;
        """;

    /// <summary>Milestone that must make each case pass (handoff, section 5).</summary>
    private static readonly ImmutableDictionary<string, string> s_milestones =
        new (string Milestone, string[] Cases)[]
        {
            ("M1", ["00"]),
            ("M3", ["01", "03", "04", "16"]),
            ("M4", ["05", "06", "07", "08", "09", "10", "17"]),
            ("M5", ["02", "11", "12", "13"]),
            ("M6", ["14", "15", "18", "19"]),
            ("M7", ["20", "21", "22", "23"]),
            ("M10", ["24"]),
            ("M11", ["25"]),
            ("M12", ["26"]),
            ("M14", ["27"]),
            ("M15", ["28"]),
            ("M16", ["29"]),
            ("M17", ["30"]),
            ("M18", ["31"]),
            ("M20", ["32"]),
            ("M21", ["33"]),
        }
        .SelectMany(m => m.Cases, (m, c) => (m.Milestone, Case: c))
        .ToImmutableDictionary(m => m.Case, m => m.Milestone);

    public static string CasesDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Cases");

    /// <summary>Installed by <c>src/Verifier/restore-solver.cs</c>.</summary>
    public static string SolverPath
    {
        get
        {
            for (var directory = AppContext.BaseDirectory; directory is not null; directory = Path.GetDirectoryName(directory))
            {
                var path = Path.Combine(directory, "artifacts", "z3", SmtSolver.Version, OperatingSystem.IsWindows() ? "z3.exe" : "z3");
                if (File.Exists(path))
                    return path;
            }

            throw new FileNotFoundException("The solver is missing: run 'dotnet run --file src/Verifier/restore-solver.cs'.");
        }
    }

    public static ImmutableArray<string> FileNames { get; } =
        [.. Directory.EnumerateFiles(CasesDirectory, "*.cs").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Cases that are known to fail. A listed case that passes is an error, so that the manifest stays accurate.
    /// </summary>
    public static ImmutableSortedSet<string> ExpectedFailures { get; } =
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "expected-failures.txt"))
            .Select(line => line.Split('#')[0].Trim())
            .Where(line => line.Length > 0)
            .ToImmutableSortedSet(StringComparer.Ordinal);

    public CSharpCompilation Compilation { get; }

    public AcceptanceSuite(params IEnumerable<KeyValuePair<string, string>> extraFeatures)
        : this(CasesDirectory, FileNames, extraFeatures)
    {
    }

    public AcceptanceSuite(string folder, IEnumerable<string> fileNames, IEnumerable<KeyValuePair<string, string>> extraFeatures)
    {
        Compilation = CreateCompilation("Cases", fileNames.Select(name => (name, Read(Path.Combine(folder, name)))), [], extraFeatures);
    }

    /// <summary>A project that proves its contracts, with the implicit usings of the SDK.</summary>
    public static CSharpCompilation CreateCompilation(
        string assemblyName, IEnumerable<(string Path, SourceText Text)> files, IEnumerable<MetadataReference> references, IEnumerable<KeyValuePair<string, string>> extraFeatures)
    {
        var parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithFeatures([new("contracts", "true"), new("verifyContracts", "true"), new("contractsSolverPath", SolverPath), .. extraFeatures]);

        return CSharpCompilation.Create(
            assemblyName,
            [
                .. files.Select(f => SyntaxFactory.ParseSyntaxTree(f.Text, parseOptions, f.Path)),
                SyntaxFactory.ParseSyntaxTree(ImplicitUsings, parseOptions, "ImplicitUsings.cs", Encoding.UTF8),
            ],
            [.. Basic.Reference.Assemblies.Net110.References.All, MetadataReference.CreateFromFile(typeof(Probatum.Contracts.NotVerifiedAttribute).Assembly.Location), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    public static SourceText ReadCase(string fileName) => Read(Path.Combine(CasesDirectory, fileName));

    private static SourceText Read(string path) => SourceText.From(File.ReadAllText(path), Encoding.UTF8);

    public static string GetMilestone(string fileName)
        => s_milestones.GetValueOrDefault(fileName[..2], "soundness");

    public CaseResult Run(string fileName)
    {
        var tree = Compilation.SyntaxTrees.Single(t => t.FilePath == fileName);
        var expected = ExpectedDiagnostic.ReadMarkers(fileName, tree.GetText());

        var stopwatch = Stopwatch.StartNew();
        var obtained = GetDiagnostics(Compilation, tree);
        stopwatch.Stop();

        return new CaseResult(
            fileName,
            Missing: [.. expected.Except(obtained.Select(o => o.Key))],
            Unexpected: [.. obtained.Where(o => !expected.Contains(o.Key)).Select(o => o.Diagnostic)],
            ExpectedCount: expected.Length,
            stopwatch.Elapsed);
    }

    public static ImmutableArray<(Diagnostic Diagnostic, ExpectedDiagnostic Key)> GetDiagnostics(CSharpCompilation compilation, SyntaxTree tree)
    {
        return [.. compilation.GetSemanticModel(tree).GetDiagnostics().Where(IsRelevant).Select(d => (d, GetKey(d)))];

        // Every error counts, whoever reports it. The warnings of the standard compiler do not.
        static bool IsRelevant(Diagnostic diagnostic)
            => diagnostic.Severity == DiagnosticSeverity.Error
                || diagnostic.Severity == DiagnosticSeverity.Warning && GetName(diagnostic) is not null;
    }

    private static ExpectedDiagnostic GetKey(Diagnostic diagnostic)
    {
        var position = diagnostic.Location.GetLineSpan();
        return new(position.Path, position.StartLinePosition.Line + 1, GetName(diagnostic) ?? diagnostic.Id, diagnostic.Severity);
    }

    /// <summary>
    /// The catalogue name of a diagnostic, or null for a diagnostic of the standard compiler.
    /// </summary>
    private static string? GetName(Diagnostic diagnostic)
        => diagnostic.Id.StartsWith("FV", StringComparison.Ordinal) ? diagnostic.Descriptor.Title.ToString(null) :
            diagnostic.Id == "CS9900" ? "ContractSyntaxError" :
            null;
}

internal sealed record CaseResult(
    string FileName,
    ImmutableArray<ExpectedDiagnostic> Missing,
    ImmutableArray<Diagnostic> Unexpected,
    int ExpectedCount,
    TimeSpan Duration)
{
    public bool Passed => Missing.IsEmpty && Unexpected.IsEmpty;

    public string Describe()
    {
        var builder = new StringBuilder();
        builder.AppendLine(FormattableString.Invariant(
            $"{(Passed ? "PASS" : "FAIL")} {AcceptanceSuite.GetMilestone(FileName)} {FileName} ({ExpectedCount - Missing.Length}/{ExpectedCount} expected diagnostics, {Unexpected.Length} unexpected, {Duration.TotalSeconds:0.0} s)"));

        foreach (var missing in Missing)
            builder.AppendLine($"    missing    {missing}");

        foreach (var unexpected in Unexpected)
            builder.AppendLine($"    unexpected {unexpected}");

        return builder.ToString();
    }
}
