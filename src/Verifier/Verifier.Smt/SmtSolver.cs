// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Verifier.Ivl;

namespace Verifier.Smt;

public enum Outcome
{
    Proved,

    /// <summary>The solver has found no proof. The values describe a state where the condition may be false.</summary>
    Failed,

    /// <summary>The solver has stopped before its conclusion. It is never a success.</summary>
    ResourceLimit,
}

/// <param name="Values">The name of the source variables, with their value in the counterexample.</param>
public sealed record ProofResult(int Id, Outcome Outcome, ImmutableArray<(string Name, SExpr Value)> Values);

/// <summary>The solver cannot be used, or it has answered with an error.</summary>
public sealed class SmtException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>Runs the queries in a process of Z3.</summary>
public static class SmtSolver
{
    /// <summary>The proofs depend on the version of the solver. <c>restore-solver.cs</c> installs this one.</summary>
    public const string Version = "5.5.0";

    /// <summary>
    /// The resources of one query, in the unit of the solver. The limit does not depend on the time, so that the result is
    /// the same on every machine.
    /// </summary>
    public const long DefaultResourceLimit = 20_000_000;

    private static readonly object s_gate = new();
    private static ImmutableDictionary<string, string?> s_versions = ImmutableDictionary<string, string?>.Empty;

    /// <summary>Throws when the executable is missing or is not the expected version.</summary>
    public static void CheckVersion(string path)
    {
        string? version;
        lock (s_gate)
        {
            if (!s_versions.TryGetValue(path, out version))
            {
                using var process = Start(path, "--version");
                version = process.StandardOutput.ReadToEnd().Trim();
                process.WaitForExit();
                s_versions = s_versions.Add(path, version);
            }
        }

        if (!$"{version} ".StartsWith($"Z3 version {Version} ", StringComparison.Ordinal))
            throw new SmtException($"'{path}' is not Z3 {Version}: {version}");
    }

    /// <summary>The results have the order of the queries.</summary>
    public static ImmutableArray<ProofResult> Run(string path, SmtScript script, CancellationToken cancellationToken)
    {
        if (script.Queries.IsEmpty)
            return [];

        CheckVersion(path);
        using var process = Start(path, "-smt2 -in");
        using var registration = cancellationToken.Register(() => Kill(process));
        try
        {
            var results = ImmutableArray.CreateBuilder<ProofResult>(script.Queries.Length);
            process.StandardInput.Write(script.Header);
            foreach (var query in script.Queries)
            {
                process.StandardInput.Write(query.Commands);
                var answer = Ask(process, "(check-sat)");
                if (answer.Atom == "unsat")
                {
                    results.Add(new ProofResult(query.Id, Outcome.Proved, []));
                    continue;
                }

                // "unknown" is the usual answer for a wrong program: the quantifiers do not let the solver be sure that
                // its counterexample is a real one.
                var outcome = answer.Atom switch
                {
                    "sat" => Outcome.Failed,
                    "unknown" => IsIncomplete(Ask(process, "(get-info :reason-unknown)")) ? Outcome.Failed : Outcome.ResourceLimit,
                    _ => throw new SmtException($"The solver has answered: {answer}"),
                };

                var values = ImmutableArray<(string, SExpr)>.Empty;
                if (outcome == Outcome.Failed && !query.Values.IsEmpty)
                {
                    var model = Ask(process, $"(get-value ({string.Join(" ", query.Values.Select(v => v.Term))}))");
                    if (model.Items.Length != query.Values.Length)
                        throw new SmtException($"The solver has answered: {model}");

                    values = [.. query.Values.Zip(model.Items, (v, m) => (v.Name, m.Items[1]))];
                }

                results.Add(new ProofResult(query.Id, outcome, values));
            }

            return results.MoveToImmutable();
        }
        catch (Exception e) when (e is IOException or FormatException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new SmtException("The solver has stopped.", e);
        }
        finally
        {
            Kill(process);
        }
    }

    private static bool IsIncomplete(SExpr reason) => reason.Items is [_, { Atom: { } text }] && text.Contains("incomplete");

    private static SExpr Ask(Process process, string command)
    {
        process.StandardInput.WriteLine(command);
        process.StandardInput.Flush();

        var answer = new StringBuilder();
        int depth = 0;
        char quote = '\0';
        do
        {
            var line = process.StandardOutput.ReadLine() ?? throw new IOException("The solver has closed its output.");
            answer.AppendLine(line);
            foreach (char c in line)
            {
                // A quoted text may have several lines, and the parentheses that it contains do not count.
                if (quote != '\0')
                    quote = c == quote ? '\0' : quote;
                else if (c is '"' or '|')
                    quote = c;
                else
                    depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            }
        }
        while (depth > 0 || quote != '\0');

        return SExpr.Parse(answer.ToString())[0];
    }

    private static Process Start(string path, string arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
            })!;
        }
        catch (Win32Exception e)
        {
            throw new SmtException($"'{path}' cannot be started: {e.Message}", e);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException)
        {
            // It has already stopped.
        }
    }
}
