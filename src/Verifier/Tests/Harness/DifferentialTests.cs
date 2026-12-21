// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>
/// Random programs are run, then verified. What the machine shows to be false must not be proved: an assertion that contradicts
/// the values of the last state, <c>assert false</c> after a program that ends, or a program without error that throws.
/// </summary>
public sealed class DifferentialTests
{
    private const int BatchSize = 100;

    /// <summary>The number of batches, and the first one, for the long campaigns.</summary>
    private static readonly int s_batches = int.TryParse(Environment.GetEnvironmentVariable("PROBATUM_DIFFERENTIAL"), out var count) ? count : 3;
    private static readonly int s_first = int.TryParse(Environment.GetEnvironmentVariable("PROBATUM_DIFFERENTIAL_FIRST"), out var first) ? first : 0;

    /// <summary>The errors of a proof. The other ones prevent it.</summary>
    private static readonly HashSet<string> s_proofs =
        ["FV0001", "FV0002", "FV0006", "FV0008", "FV0009", "FV0010", "FV0014", "FV0016", "FV0024", "FV0027", "FV0028", "FV0029", "FV0030", "FV0032", "FV0035", "FV0037", "FV0041"];

    private sealed record Candidate(int Seed, ProgramGenerator Program)
    {
        public string Path => $"P{Seed}.cs";

        /// <summary>The values of the variables, then the ones of the conditions. An exception is the only value of a program that throws.</summary>
        public object?[] Values { get; set; } = [];
    }

    [Fact]
    public void TheProofsAgreeWithTheMachine()
    {
        var failures = new ConcurrentBag<string>();
        var statistics = new ConcurrentDictionary<string, int>();
        for (int batch = s_first; batch < s_first + s_batches; batch++)
            RunBatch(batch, failures, statistics);

        var summary = string.Join("\n", statistics.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Value,6} {s.Key}"));
        var report = failures.Order(StringComparer.Ordinal).ToList();
        TestContext.Current.TestOutputHelper?.WriteLine(summary);
        if (Environment.GetEnvironmentVariable("PROBATUM_DIFFERENTIAL_LOG") is { } log)
            File.WriteAllText(log, summary + "\n" + string.Join("\n", report));

        Assert.True(report.Count == 0, string.Join("\n", report.Take(5)));
        Assert.True(statistics.GetValueOrDefault("programs compared") > 0);
    }

    private static CSharpCompilation Compile(string name, IEnumerable<(string Path, string Text)> files)
        => AcceptanceSuite.CreateCompilation(name, files.Append(("Declarations.cs", ProgramGenerator.Declarations)).Select(f => (f.Item1, SourceText.From(f.Item2, Encoding.UTF8))), [], []);

    private static void RunBatch(int batch, ConcurrentBag<string> failures, ConcurrentDictionary<string, int> statistics)
    {
        var candidates = Enumerable.Range(batch * BatchSize, BatchSize).Select(seed =>
        {
            var program = new ProgramGenerator(seed);
            program.Generate();
            return new Candidate(seed, program);
        }).ToList();

        // The compiler refuses some programs, for reasons that have nothing to do with the contracts.
        var wrong = Compile("Run", candidates.Select(c => (c.Path, WriteRunnable(c)))).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToLookup(d => d.Location.GetLineSpan().Path);
        foreach (var errors in wrong)
            Count($"refused by the compiler: {errors.First().Id} {(errors.First().Location.SourceTree!.GetText().ToString(errors.First().Location.SourceTree.GetText().Lines.GetLineFromPosition(errors.First().Location.SourceSpan.Start).Span))}");

        candidates.RemoveAll(c => wrong.Contains(c.Path));
        using var stream = new MemoryStream();
        var emitted = Compile("Run", candidates.Select(c => (c.Path, WriteRunnable(c)))).Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        // The sources are compiled for a newer runtime than the one of the tests.
        var context = new AssemblyLoadContext(name: null, isCollectible: true);
        context.Resolving += (_, name) => Assembly.Load(name.Name!);
        stream.Position = 0;
        var assembly = context.LoadFromStream(stream);
        foreach (var candidate in candidates)
        {
            try
            {
                candidate.Values = (object?[])assembly.GetType($"P{candidate.Seed}")!.GetMethod("Run")!.Invoke(null, BindingFlags.DoNotWrapExceptions, binder: null, [], culture: null)!;
            }
            catch (Exception exception)
            {
                candidate.Values = [exception];
            }
        }

        var texts = candidates.ToDictionary(c => c.Path, WriteVerified);
        var verified = Compile("Verify", texts.Select(t => (t.Key, t.Value.Text)));
        var trees = verified.SyntaxTrees.ToDictionary(t => t.FilePath);
        Parallel.ForEach(candidates, new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken }, candidate =>
        {
            var (text, assertions) = texts[candidate.Path];
            try
            {
                Compare(candidate, text, assertions, AcceptanceSuite.GetDiagnostics(verified, trees[candidate.Path]));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add($"seed {candidate.Seed}: the verifier fails\n{exception}\n{text}");
            }
        });

        void Count(string what) => statistics.AddOrUpdate(what, 1, (_, n) => n + 1);

        void Compare(Candidate candidate, string text, ImmutableArray<(int Line, string Text)> assertions, ImmutableArray<(Diagnostic Diagnostic, ExpectedDiagnostic Key)> diagnostics)
        {
            // The solver is installed: when it is not available, it has not understood the question.
            if (diagnostics.FirstOrDefault(d => d.Diagnostic.Id == "FV0050").Diagnostic is { } solver)
            {
                failures.Add($"seed {candidate.Seed}: {solver.GetMessage(CultureInfo.InvariantCulture)}\n{text}");
                return;
            }

            // The specification is refused, or the code is: nothing is proved.
            if (diagnostics.FirstOrDefault(d => !s_proofs.Contains(d.Diagnostic.Id)).Diagnostic is { } unsupported)
            {
                Count($"not supported: {unsupported.Id} {unsupported.GetMessage(CultureInfo.InvariantCulture)}");
                return;
            }

            var refusal = diagnostics.FirstOrDefault(d => assertions.All(a => a.Line != d.Key.Line)).Key;
            if (candidate.Values is [Exception exception])
            {
                Count(refusal is null ? "programs that throw, accepted" : $"programs that throw, refused: {exception.GetType().Name}");
                if (refusal is null)
                    failures.Add($"seed {candidate.Seed}: the program throws '{exception.GetType().Name}'\n{text}");

                return;
            }

            // An obligation that fails is assumed after it, and it can be false for a program that ends: a division by zero gives an infinity.
            if (refusal is not null)
            {
                Count("programs that end, refused: " + refusal.Name);
                return;
            }

            Count("programs compared");
            foreach (var (line, assertion) in assertions)
            {
                if (diagnostics.All(d => d.Key.Line != line))
                    failures.Add($"seed {candidate.Seed}: '{assertion}' is proved\n{text}");
            }
        }
    }

    /// <summary>The program that the machine runs. It returns what it observes.</summary>
    private static string WriteRunnable(Candidate candidate)
    {
        var program = candidate.Program;
        var builder = new StringBuilder($"#nullable enable annotations\n[NotVerified]\npublic static class P{candidate.Seed}\n{{\npublic static object?[] Run()\n{{\nchecked\n{{\n");
        foreach (var (name, type, value) in program.Parameters)
            builder.Append($"{type} {name} = {value};\n");

        builder.Append(program.Body).Append($"var values = new object?[{program.Observed.Count + program.Conditions.Count}];\n");
        for (int i = 0; i < program.Observed.Count; i++)
            builder.Append($"values[{i}] = {program.Observed[i].Name};\n");

        for (int i = 0; i < program.Conditions.Count; i++)
            builder.Append($"try {{ values[{program.Observed.Count + i}] = {program.Conditions[i]}; }} catch (Exception) {{ }}\n");

        return builder.Append("return values;\n}\n}\n}\n").ToString();
    }

    /// <summary>The same program with contracts. Each assertion is false, and has a branch of its own.</summary>
    private static (string Text, ImmutableArray<(int Line, string Text)> Assertions) WriteVerified(Candidate candidate)
    {
        var program = candidate.Program;
        var assertions = new List<string> { "false" };
        if (candidate.Values is not [Exception])
        {
            foreach (var ((name, type), value) in program.Observed.Zip(candidate.Values))
                assertions.Add(value is double.NaN or float.NaN ? $"!double.IsNaN({(type.EndsWith('?') ? $"{name}.Value" : name)})" : $"{name} != {Format(value, type)}");

            foreach (var (condition, value) in program.Conditions.Zip(candidate.Values.Skip(program.Observed.Count)))
            {
                if (value is bool isTrue)
                    assertions.Add(isTrue ? $"!({condition})" : condition);
            }
        }

        var builder = new StringBuilder($"#nullable enable annotations\npublic static class P{candidate.Seed}\n{{\npublic static void Run({string.Join(", ", program.Parameters.Select(p => $"{p.Type} {p.Name}").Append("int choice"))})\n");
        foreach (var (name, _, value) in program.Parameters)
            builder.Append(value.EndsWith("NaN", StringComparison.Ordinal) ? $"requires double.IsNaN({name})\n" : $"requires {name} == {value}\n");

        builder.Append("{\nchecked\n{\n").Append(program.Body);
        int line = builder.ToString().Count(c => c == '\n');
        var lines = ImmutableArray.CreateBuilder<(int, string)>();
        for (int i = 0; i < assertions.Count; i++)
        {
            builder.Append($"if (choice == {i})\n{{\nassert true && ({assertions[i]});\nreturn;\n}}\n");
            lines.Add((line + 3 + 5 * i, assertions[i]));
        }

        return (builder.Append("}\n}\n}\n").ToString(), lines.ToImmutable());
    }

    private static string Format(object? value, string type) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        string s => $"\"{s}\"",
        char c => $"(char){(int)c}",
        double.PositiveInfinity => "double.PositiveInfinity",
        double.NegativeInfinity => "double.NegativeInfinity",
        float.PositiveInfinity => "float.PositiveInfinity",
        float.NegativeInfinity => "float.NegativeInfinity",
        double d => d.ToString("R", CultureInfo.InvariantCulture) + "d",
        float f => f.ToString("R", CultureInfo.InvariantCulture) + "f",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
        Enum e => $"({type.TrimEnd('?')})({Convert.ToInt64(e, CultureInfo.InvariantCulture)})",
        IFormattable n => $"({n.ToString(null, CultureInfo.InvariantCulture)})",
        _ => throw new NotSupportedException(value.GetType().Name),
    };
}
