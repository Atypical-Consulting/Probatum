// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;
using Verifier.Ivl;
using Verifier.Smt;

namespace Verifier.UnitTests;

/// <summary>Runs the solver that <c>restore-solver.cs</c> has installed.</summary>
internal static class Solver
{
    public static string Path { get; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(
        GetDirectory(), "..", "..", "..", "..", "artifacts", "z3", SmtSolver.Version, OperatingSystem.IsWindows() ? "z3.exe" : "z3"));

    public static IvlProgram Parse(string text) => new IvlParser(Prelude.Instance.GetResultSort).Parse(text);

    /// <summary>The identifiers of the assertions that are not proved, with the reason.</summary>
    public static (int Id, Outcome Outcome)[] Check(string program, string? excludedAxiom = null, long resourceLimit = SmtSolver.DefaultResourceLimit)
        => [.. Run(program, excludedAxiom, resourceLimit).Where(r => r.Outcome != Outcome.Proved).Select(r => (r.Id, r.Outcome))];

    public static IEnumerable<ProofResult> Run(string program, string? excludedAxiom = null, long resourceLimit = SmtSolver.DefaultResourceLimit)
        => SmtSolver.Run(Path, new SmtScript(Parse(program), resourceLimit, excludedAxiom: excludedAxiom), CancellationToken.None);

    private static string GetDirectory([CallerFilePath] string path = "") => System.IO.Path.GetDirectoryName(path)!;
}
