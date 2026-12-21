// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Verifier.Ivl;
using Verifier.Smt;
using Verifier.VcGen;
using Xunit;
using Assert = Xunit.Assert;

namespace Verifier.UnitTests;

public class VcGeneratorTests
{
    /// <summary>Counts from 0 to n.</summary>
    private const string Loop = """
        (program count
          (procedure count
            (block entry
              (havoc (n Int))
              (assume (<= 0 n))
              (assign (i Int) 0)
              (goto head))
            (block head
              (invariant 1 2 (and (<= 0 i) (<= i n)) (i i) (n n))
              (goto body exit))
            (block body
              (assume (< i n))
              (assign (i Int) (+ i STEP))
              (goto head))
            (block exit
              (assume (not (< i n)))
              (assert 3 (= i n) (i i))
              (goto))))
        """;

    [Theory]
    [InlineData("1", "")]
    [InlineData("2", "2")]
    [InlineData("(- 1)", "2")]
    public void LoopIsCutByItsInvariant(string step, string failures)
        => Assert.Equal(failures, string.Join(" ", Solver.Check(Loop.Replace("STEP", step)).Select(f => f.Id)));

    [Fact]
    public void CounterexampleGivesTheValuesOfTheVariables()
    {
        var result = Solver.Run("""
            (program test (procedure test (block entry
              (havoc (x Int))
              (assume (<= 10 x))
              (assert 1 (not (= x 10)) (x x))
              (goto))))
            """).Single();

        Assert.Equal(Outcome.Failed, result.Outcome);
        Assert.Equal("x = 10", string.Join(", ", result.Values.Select(v => $"{v.Name} = {v.Value}")));
    }

    [Fact]
    public void AssignmentOfABranchIsMergedWithTheOtherOne()
        => Assert.Equal([(2, Outcome.Failed)], Solver.Check("""
            (program test (procedure test
              (block entry (havoc (x Int)) (assign (y Int) 0) (goto then else))
              (block then (assume (< x 0)) (assign (y Int) (- 0 x)) (goto end))
              (block else (assume (not (< x 0))) (assign (y Int) x) (goto end))
              (block end (assert 1 (<= 0 y)) (assert 2 (= x y)) (goto))))
            """));

    [Fact]
    public void AssertionIsAssumedAfterItsFailure()
        => Assert.Equal([(1, Outcome.Failed)], Solver.Check("""
            (program test (procedure test (block entry (havoc (x Int)) (assert 1 (< 0 x)) (assert 2 (<= 0 x)) (goto))))
            """));

    [Fact]
    public void ResourceLimitIsNotASuccess()
    {
        // Fermat's last theorem for the exponent 3 is out of reach.
        var results = Solver.Check("""
            (program test (procedure test (block entry
              (havoc (x Int)) (havoc (y Int)) (havoc (z Int))
              (assume (and (< 0 x) (< 0 y) (< 0 z)))
              (assert 1 (not (= (+ (* x (* x x)) (* y (* y y))) (* z (* z z)))))
              (goto))))
            """, resourceLimit: 100_000);

        Assert.Equal([(1, Outcome.ResourceLimit)], results);
    }

    [Fact]
    public void InvalidTextIsAnError()
        => Assert.Throws<SmtException>(() => SmtSolver.Run(
            Solver.Path,
            new SmtScript(new IvlProgram { Name = "test", Axioms = { new Variable("unknown", Sort.Bool) }, Procedures = { new Procedure("p") { Blocks = { new Block("entry") { Statements = { new Ivl.Assert(new Variable("x", Sort.Bool), 1, []) } } } } } }, 1000),
            CancellationToken.None));

    /// <summary>The solver explains this error on several lines, with parentheses.</summary>
    [Fact]
    public void IllTypedCallIsAnError()
    {
        var function = new Function("f", [Sort.Int], Sort.Bool);
        var program = new IvlProgram
        {
            Name = "test",
            Functions = { function },
            Procedures = { new Procedure("p") { Blocks = { new Block("entry") { Statements = { new Ivl.Assert(Expr.Apply("f", Sort.Bool, new Variable("true", Sort.Bool)), 1, []) } } } } },
        };
        Assert.Throws<SmtException>(() => SmtSolver.Run(Solver.Path, new SmtScript(program, 1000), CancellationToken.None));
    }

    [Fact]
    public void ProgramCanBeReadBack()
    {
        var text = Solver.Parse(Loop.Replace("STEP", "1")).ToString();
        Assert.Equal(text, Solver.Parse(text).ToString());
    }

    /// <summary>The edge that enters the inner loop is on the cycle of the outer one.</summary>
    [Fact]
    public void BodyOfTheInnerLoopIsVerified()
        => Assert.Equal([(4, Outcome.Failed), (5, Outcome.Failed), (6, Outcome.Failed)], Solver.Check("""
            (program test (procedure test
              (block entry (havoc (n Int)) (assign (i Int) 0) (goto outer))
              (block outer (invariant 1 2 (<= 0 i)) (goto enter exit))
              (block enter (assume (< i n)) (assign (j Int) 0) (goto inner))
              (block inner (invariant 3 4 (<= 0 j)) (goto step leave))
              (block step (assume (< j n)) (assert 5 (= i 0)) (assign (j Int) (- j 1)) (goto inner))
              (block leave (assume (not (< j n))) (assert 6 (= i 0)) (assign (i Int) (+ i 1)) (goto outer))
              (block exit (assume (not (< i n))) (goto))))
            """).OrderBy(f => f.Id));

    [Fact]
    public void NestedLoopsForgetWhatTheInnerOneModifies()
        => Assert.Equal([(5, Outcome.Failed)], Solver.Check("""
            (program test (procedure test
              (block entry (havoc (n Int)) (assume (<= 0 n)) (assign (i Int) 0) (assign (j Int) 0) (assign (k Int) 7) (goto outer))
              (block outer (invariant 1 2 (<= 0 i)) (goto enter exit))
              (block enter (assume (< i n)) (assign (j Int) 0) (goto inner))
              (block inner (invariant 3 4 (<= 0 j)) (goto step leave))
              (block step (assume (< j n)) (assign (j Int) (+ j 1)) (goto inner))
              (block leave (assume (not (< j n))) (assign (i Int) (+ i 1)) (goto outer))
              (block exit (assume (not (< i n))) (assert 5 (= j 0)) (assert 6 (= k 7)) (goto))))
            """));
}
