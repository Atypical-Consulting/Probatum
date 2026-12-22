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
        KeyValuePair<string, string>[] features = [new("contractsDumpIvl", folder)];
        foreach (var (directory, files) in new[] { (AcceptanceSuite.CasesDirectory, AcceptanceSuite.FileNames), (SoundnessTests.Folder, SoundnessTests.Files) })
        {
            var suite = new AcceptanceSuite(directory, files, features);
            foreach (var file in files)
                suite.Run(file);
        }

        return folder;
    });

    /// <summary>A program can only be given once to the solver, which cuts its loops.</summary>
    private static IEnumerable<Func<IvlProgram>> GetPrograms()
        => Directory.EnumerateFiles(s_folder.Value, "*.ivl").Order(StringComparer.Ordinal).Select(File.ReadAllText)
            .Select(text => (Func<IvlProgram>)(() => new IvlParser(Prelude.Instance.GetResultSort).Parse(text)));

    private static HashSet<int> GetFailures(IvlProgram program, int seed = 0)
        => [.. SmtSolver.Run(AcceptanceSuite.SolverPath, new SmtScript(program, SmtSolver.DefaultResourceLimit, seed), TestContext.Current.CancellationToken)
            .Where(r => r.Outcome != Outcome.Proved).Select(r => r.Id)];

    /// <summary>The members whose end, or a loop, cannot be reached, each for a reason that the source explains.</summary>
    private static readonly string[] s_expectedContradictions =
    [
        // They do not return.
        "ControlFlow.FinallyThrows()",
        "Iterations.Forever()",
        "Iterators.Forever()",
        "Termination.Server()",

        // The source assumes or declares a contradiction.
        "AssertAssume.Vacuous()",
        "invariant of Contradiction",

        // "ensures false" is assumed after a recursive call, whose termination is the obligation that fails.
        "Functions.Anything(int)",
        "Functions.Even(int)",
        "Functions.Odd(int)",

        // The invariant that does not hold on entry is false at the head of the loop.
        "ForEach.BadEntry(int[]): loop.4",
        "Loops.BadEntry(int): loop.5",
        "NestedLoops.Entry(int): loop.9",

        // What follows the obligation that fails is impossible: an integer under an empty limit, an object outside of the frame
        // that changes, a write after the end of a span, a non-null element that is null (also in a tuple), a union element that is empty, and a stack
        // that contains more than its capacity.
        "Clients.Use(ISource)",
        "IntListClient.UseInvalid(IntList)",
        "Nullability.FirstOfNew()",
        "SpanTraps.FromTheEnd(System.Span<int>)",
        "StackClient.Overflow()",
        "TupleConversions.NewArray(int)",
        "Unions.Arrays()",
    ];

    /// <summary>
    /// <c>assert false</c> at the end of a procedure, or at the head of a loop, must fail: the axioms or the hypotheses would contradict each other otherwise,
    /// and everything would be proved.
    /// </summary>
    [Fact]
    public void NoProofComesFromAContradiction()
    {
        var contradictions = new List<string>();
        foreach (var parse in GetPrograms())
        {
            // An obligation that fails must not become a hypothesis for the rest of the member.
            var program = parse();
            var expected = GetFailures(parse());
            foreach (var block in program.Procedures.SelectMany(p => p.Blocks))
            {
                for (int i = 0; i < block.Statements.Count; i++)
                {
                    if (block.Statements[i] is Ivl.Assert assert && expected.Contains(assert.Id))
                        block.Statements[i] = assert with { IsAssumed = false };
                }
            }

            var ends = new List<(string Procedure, int Id)>();
            foreach (var procedure in program.Procedures)
            {
                foreach (var block in procedure.Blocks.Where(b => b.Successors.Count == 0))
                {
                    ends.Add((procedure.Name, 1_000_000 + ends.Count));
                    block.Statements.Add(new Ivl.Assert(Expr.False, ends[^1].Id, []));
                }

                // A loop that is never entered would hide its body, and what follows it.
                foreach (var block in procedure.Blocks.Where(b => b.Invariants is not null))
                {
                    ends.Add(($"{procedure.Name}: {block.Label}", 1_000_000 + ends.Count));
                    block.Statements.Insert(0, new Ivl.Assert(Expr.False, ends[^1].Id, []) { IsAssumed = false });
                }
            }

            var failures = GetFailures(program);
            contradictions.AddRange(ends.GroupBy(e => e.Procedure).Where(g => !g.Any(e => failures.Contains(e.Id))).Select(g => g.Key));
        }

        Assert.Equal(s_expectedContradictions.Order(StringComparer.Ordinal), contradictions.Order(StringComparer.Ordinal));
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
