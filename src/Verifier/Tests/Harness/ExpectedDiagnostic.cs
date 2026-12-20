// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Verifier.Acceptance;

/// <summary>
/// A diagnostic of the suite, expected or obtained. Two diagnostics are the same when all four components are equal.
/// </summary>
internal sealed record ExpectedDiagnostic(string File, int Line, string Name, DiagnosticSeverity Severity)
{
    private static readonly Regex s_marker = new(@"//!\s*(?<list>.*?)\s*$", RegexOptions.CultureInvariant);

    public override string ToString()
        => $"{File}({Line}): {(Severity == DiagnosticSeverity.Warning ? "warning " : "")}{Name}";

    /// <summary>
    /// Reads the <c>//! A, warning B</c> markers. The format is described in the README of the case folder.
    /// </summary>
    public static ImmutableArray<ExpectedDiagnostic> ReadMarkers(string file, SourceText text)
    {
        var builder = ImmutableArray.CreateBuilder<ExpectedDiagnostic>();
        foreach (var line in text.Lines)
        {
            // A full-line comment may mention the marker without being one.
            var content = line.ToString();
            if (content.AsSpan().TrimStart().StartsWith("//") || s_marker.Match(content) is not { Success: true } match)
                continue;

            foreach (var entry in match.Groups["list"].Value.Split(','))
            {
                var words = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                builder.Add(words switch
                {
                    ["warning", var name] => new(file, line.LineNumber + 1, name, DiagnosticSeverity.Warning),
                    [var name] => new(file, line.LineNumber + 1, name, DiagnosticSeverity.Error),
                    _ => throw new FormatException($"{file}({line.LineNumber + 1}): malformed marker '{entry}'"),
                });
            }
        }

        return builder.ToImmutable();
    }
}
