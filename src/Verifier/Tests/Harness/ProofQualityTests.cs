// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Verifier.Ivl;
using Verifier.Smt;
using Xunit;
using Assert = Xunit.Assert;

namespace Verifier.Acceptance;

/// <summary>
/// Questions about the proofs themselves (handoff, section 8). The programs come from the dump of the acceptance suite.
/// </summary>
public sealed class ProofQualityTests
{
    private static readonly Lazy<string> s_folder = new(() =>
    {
        var folder = Directory.CreateTempSubdirectory("probatum-").FullName;
        var suite = new AcceptanceSuite(new KeyValuePair<string, string>("contractsDumpIvl", folder));
        foreach (var file in AcceptanceSuite.FileNames)
            suite.Run(file);

        return folder;
    });

    /// <summary>A program can only be given once to the solver, which cuts its loops.</summary>
    private static IEnumerable<Func<IvlProgram>> GetPrograms()
        => Directory.EnumerateFiles(s_folder.Value, "*.ivl").Order(StringComparer.Ordinal).Select(File.ReadAllText)
            .Select(text => (Func<IvlProgram>)(() => new IvlParser(Prelude.Instance.GetResultSort).Parse(text)));

    private static HashSet<int> GetFailures(IvlProgram program, int seed = 0)
        => [.. SmtSolver.Run(AcceptanceSuite.SolverPath, new SmtScript(program, SmtSolver.DefaultResourceLimit, seed), TestContext.Current.CancellationToken)
            .Where(r => r.Outcome != Outcome.Proved).Select(r => r.Id)];

    /// <summary>
    /// <c>assert false</c> at the end of a procedure must fail: the axioms or the hypotheses would contradict each other otherwise,
    /// and everything would be proved.
    /// </summary>
    [Fact]
    public void NoProofComesFromAContradiction()
    {
        var contradictions = new List<string>();
        foreach (var parse in GetPrograms())
        {
            // After an assertion that fails, the rest is proved under a false hypothesis.
            var program = parse();
            if (GetFailures(parse()).Count > 0)
                continue;

            var ends = new List<(string Procedure, int Id)>();
            foreach (var procedure in program.Procedures)
            {
                foreach (var block in procedure.Blocks.Where(b => b.Successors.Count == 0))
                {
                    ends.Add((procedure.Name, 1_000_000 + ends.Count));
                    block.Statements.Add(new Ivl.Assert(Expr.False, ends[^1].Id, []));
                }
            }

            var failures = GetFailures(program);
            contradictions.AddRange(ends.GroupBy(e => e.Procedure).Where(g => !g.Any(e => failures.Contains(e.Id))).Select(g => g.Key));
        }

        // The first one contains "assume false", and the second one never returns.
        Assert.Equal(["AssertAssume.Vacuous()", "Termination.Server()"], contradictions);
    }

    /// <summary>A proof that depends on the random choices of the solver would appear and disappear with unrelated edits.</summary>
    [Fact]
    public void ProofsDoNotDependOnTheSeed()
    {
        var unstable = new List<string>();
        foreach (var parse in GetPrograms())
        {
            var expected = GetFailures(parse());
            for (int seed = 1; seed < 5; seed++)
            {
                if (!GetFailures(parse(), seed).SetEquals(expected))
                    unstable.Add($"{parse().Name} (seed {seed})");
            }
        }

        Assert.Empty(unstable);
    }
}
