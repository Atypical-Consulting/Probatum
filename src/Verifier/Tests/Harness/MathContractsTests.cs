// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Probatum.Contracts;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>The contracts of Math are assumed: the machine must respect them, at the limits of the types too.</summary>
public sealed class MathContractsTests
{
    private const string Values = """
        [NotVerified] public static class Values
        {
            public static readonly sbyte[] sbytes = [0, 1, -1, 7, -8, 127, -127, -128];
            public static readonly byte[] bytes = [0, 1, 7, 128, 255];
            public static readonly short[] shorts = [0, 1, -1, 300, -300, 32767, -32768];
            public static readonly ushort[] ushorts = [0, 1, 300, 65535];
            public static readonly int[] ints = [0, 1, -1, 2, 3, 27, 28, 29, 1000, -1000, int.MaxValue, int.MinValue];
            public static readonly uint[] uints = [0, 1, 1000, uint.MaxValue];
            public static readonly long[] longs = [0, 1, -1, 1000, -1000, long.MaxValue, long.MinValue];
            public static readonly ulong[] ulongs = [0, 1, 1000, ulong.MaxValue];
            public static readonly decimal[] decimals =
                [0, 1, -1, 0.5m, -0.5m, 1.5m, 2.5m, -2.5m, 0.005m, 0.015m, -0.015m, 2.345m, 2.3450000000000000000000000001m, 0.9999m, -0.9999m, 0.0000000000000000000000000001m, 1234567.895m, -7900000000000000000000000000m, 7900000000000000000000000000m];
            public static readonly double[] doubles = [.. Numbers()];
            public static readonly float[] floats = [.. Numbers().Select(d => (float)d), float.Epsilon, -float.Epsilon, float.MaxValue, float.MinValue, 0.49999997f, 8388607.5f, 16777217f];
            public static readonly MidpointRounding[] MidpointRoundings = [MidpointRounding.ToEven, MidpointRounding.AwayFromZero, MidpointRounding.ToZero];

            private static IEnumerable<double> Numbers()
            {
                double[] positive = [0, 1, 0.5, 1.5, 2.5, 0.49999999999999994, 0.99999999999999989, 1.0000000000000002, 1e-20, 2, 3, 1e10 + 0.3, 4503599627370495.5, 4503599627370497.5, 9007199254740993, 1e300, double.MaxValue, double.Epsilon, 1e-310, double.PositiveInfinity];
                var random = new Random(0);
                return positive.Concat(Enumerable.Range(0, 200).Select(_ => Math.Exp(random.NextDouble() * 80 - 40))).SelectMany(d => new[] { d, -d }).Append(double.NaN);
            }
        }
        """;

    [Fact]
    public void TheMachineRespectsTheContracts()
    {
        var text = typeof(ContractSourceAttribute).Assembly.GetCustomAttributesData().Where(a => a.AttributeType == typeof(ContractSourceAttribute))
            .Select(a => (string)a.ConstructorArguments[0].Value!).Single(t => t.Contains("contracts for MathF"));
        var program = new StringBuilder();
        int count = 0;
        foreach (Match type in Regex.Matches(text, @"contracts for (\w+)\s*\{(.*?)\n\}", RegexOptions.Singleline))
        {
            foreach (var member in type.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var lines = member.Split('\n', StringSplitOptions.TrimEntries);
                var signature = Regex.Match(lines[0], @"^public static pure (\w+) (\w+)\((.*)\)$");
                Assert.True(signature.Success, lines[0]);
                var parameters = signature.Groups[3].Value.Split(", ").Select(p => p.Split(' ')).ToList();
                var call = $"{type.Groups[1].Value}.{signature.Groups[2].Value}({string.Join(", ", parameters.Select(p => p[1]))})";
                program.AppendLine($"public static IEnumerable<string> M{count++}() {{");
                foreach (var parameter in parameters)
                    program.AppendLine($"foreach (var {parameter[1]} in Values.{parameter[0]}s)");

                var name = $"$\"{type.Groups[1].Value}.{signature.Groups[2].Value}({string.Join(", ", parameters.Select(p => $"{p[0]} {{{p[1]}}}"))}) = {{result}}: ";
                program.AppendLine("{ var result = default(" + signature.Groups[1].Value + ");");
                foreach (var clause in lines.Skip(1).Where(l => l.StartsWith("requires ")).Select(l => l["requires ".Length..].Split(" otherwise ")))
                {
                    // The caller can catch the exception that a clause names: it has to be this one.
                    program.AppendLine(clause.Length == 1
                        ? $"if (!({clause[0]})) continue;"
                        : $"if (!({clause[0]})) {{ string? wrong = null; try {{ result = {call}; wrong = \"nothing\"; }} catch ({clause[1]}) {{ }} if (wrong != null) yield return {name}{clause[1]}\"; continue; }}");
                }

                program.AppendLine($"result = {call};");
                foreach (var clause in lines.Skip(1).Where(l => l.StartsWith("ensures ")).Select(l => l["ensures ".Length..].Split(" ==> ")))
                    program.AppendLine($"if (!({(clause.Length == 1 ? clause[0] : $"!({clause[0]}) || ({clause[1]})")})) yield return {name}{string.Join(" ==> ", clause).Replace("{", "{{")}\";");

                program.AppendLine("} }");
            }
        }

        var source = $"#nullable enable\n[NotVerified] public static class Program {{\n{program}\n}}\n{Values}";
        var compilation = AcceptanceSuite.CreateCompilation("Math", [("Math.cs", SourceText.From(source, Encoding.UTF8))], [], []);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
        stream.Position = 0;
        // The source is compiled for a newer runtime than the one of the tests.
        var context = new AssemblyLoadContext("Math", isCollectible: true);
        context.Resolving += (_, name) => Assembly.Load(name.Name!);
        var checks = context.LoadFromStream(stream).GetTypes().Single(t => t.Name == "Program").GetMethods(BindingFlags.Public | BindingFlags.Static);
        Assert.Equal(count, checks.Length);
        Assert.Empty(checks.SelectMany(m => ((IEnumerable<string>)m.Invoke(null, null)!).Take(3)));
        context.Unload();
    }
}
