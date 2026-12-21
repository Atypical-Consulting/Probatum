// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Text;
using Verifier.Ivl;
using Verifier.VcGen;

namespace Verifier.Smt;

/// <summary>A question for the solver, with the commands that come before it.</summary>
/// <param name="Values">The terms to evaluate when the proof fails.</param>
public sealed record SmtQuery(string Commands, int Id, ImmutableArray<(string Name, string Term)> Values)
{
    /// <summary>The named facts that the question can use.</summary>
    public ImmutableArray<string> Facts { get; init; } = [];

    public string Check => GetCheck(Facts);

    /// <summary>The same question, with a part of the named facts.</summary>
    public static string GetCheck(ImmutableArray<string> facts) => facts.IsEmpty ? "(check-sat)" : $"(check-sat-assuming ({string.Join(" ", facts)}))";
}

/// <summary>What the solver receives for a program: a common part, then one query for each obligation.</summary>
public sealed class SmtScript
{
    public string Header { get; }
    public long ResourceLimit { get; }
    public ImmutableArray<SmtQuery> Queries { get; }

    /// <summary>The facts that have a name in the script, which the solver gives when a proof has used them. Empty without the cores.</summary>
    public ImmutableDictionary<string, Fact> NamedFacts { get; }

    /// <param name="seed">The random seed of the solver. It is constant, except in the tests that check the stability of the proofs.</param>
    /// <param name="excludedAxiom">For the tests: an axiom of the prelude to leave out.</param>
    /// <param name="explained">Only asks the questions that it accepts, and which facts their proofs need. The script of a verification asks all of them, without this parameter.</param>
    public SmtScript(IvlProgram program, long resourceLimit, int seed = 0, string? excludedAxiom = null, Func<int, bool>? explained = null)
    {
        var conditions = program.Procedures.Select(p => (p.Name, Condition: VcGenerator.Generate(p))).ToList();
        var expressions = program.Axioms.Concat(conditions.SelectMany(c => c.Condition.Blocks).SelectMany(
            b => b.Facts.Select(f => f.Condition).Append(b.Entry).Concat(b.Obligations.SelectMany(o => o.Assumptions.Select(a => a.Condition).Append(o.Goal).Concat(o.Values.Select(v => v.Value)))))).ToList();

        var sorts = new HashSet<Sort>();
        var functions = new HashSet<string>();
        foreach (var expression in expressions)
            collect(expression);

        sorts.UnionWith(program.Functions.SelectMany(f => f.Parameters.Add(f.Result)));
        sorts.UnionWith(program.Datatypes.SelectMany(d => d.Constructors).SelectMany(c => c.Fields).Select(f => f.Sort));
        sorts.UnionWith(conditions.SelectMany(c => c.Condition.Variables).Select(v => v.Sort));

        var (declarations, axioms) = Prelude.Instance.Instantiate(sorts, functions, [.. program.Datatypes.Select(d => d.Sort.ToString())], excludedAxiom);
        var header = new StringBuilder();
        if (explained is not null)
            header.AppendLine("(set-option :produce-unsat-cores true)");

        // The triggers of the prelude and of the translator decide of the instantiations: the model based ones would make
        // the proofs depend on the search.
        header.AppendLine("(set-option :auto_config false)");
        header.AppendLine("(set-option :smt.mbqi false)");
        header.AppendLine("(set-option :smt.case_split 3)");
        header.AppendLine("(set-option :smt.delay_units true)");
        header.AppendLine("(set-option :type_check true)");
        header.AppendLine($"(set-option :smt.random_seed {seed})");
        header.AppendLine($"(set-option :rlimit {resourceLimit})");
        header.Append(declarations);
        if (program.Datatypes.Count > 0)
        {
            header.Append("(declare-datatypes (").Append(string.Join(" ", program.Datatypes.Select(d => $"({Print(d.Sort)} 0)"))).Append(") (");
            foreach (var datatype in program.Datatypes)
            {
                header.Append('(').Append(string.Join(" ", datatype.Constructors.Select(
                    c => $"({IvlPrinter.Quote(c.Name)}{string.Concat(c.Fields.Select(f => $" ({IvlPrinter.Quote(f.Name)} {Print(f.Sort)})"))})"))).Append(')');
            }

            header.AppendLine("))");
        }

        header.Append(axioms);
        foreach (var function in program.Functions)
            header.AppendLine($"(declare-fun {IvlPrinter.Quote(function.Name)} ({string.Join(" ", function.Parameters.Select(Print))}) {Print(function.Result)})");

        foreach (var axiom in program.Axioms)
            header.AppendLine($"(assert {axiom})");

        Header = header.ToString();
        ResourceLimit = resourceLimit;

        var queries = ImmutableArray.CreateBuilder<SmtQuery>();
        var names = ImmutableDictionary.CreateBuilder<string, Fact>();
        var scope = new List<string>();
        var commands = new StringBuilder();
        foreach (var (name, condition) in conditions)
        {
            scope.Clear();
            commands.AppendLine($"; {name.Replace('\n', ' ')}").AppendLine("(push)");
            foreach (var variable in condition.Variables)
                commands.AppendLine($"(declare-const {variable} {Print(variable.Sort)})");

            for (int i = 0; i < condition.Blocks.Length; i++)
            {
                var block = condition.Blocks[i];
                add(block.Entry);
                if (!block.Obligations.IsEmpty)
                {
                    commands.AppendLine("(push)");

                    // The paths that avoid the block say nothing about it.
                    for (int j = 0; j < i; j++)
                    {
                        if (!block.Ancestors.Contains(j))
                            commands.AppendLine($"(assert (not {condition.Blocks[j].Reached}))");
                    }

                    int known = 0;
                    int outer = scope.Count;
                    foreach (var obligation in block.Obligations)
                    {
                        foreach (var assumption in obligation.Assumptions.Skip(known))
                            addFact(assumption);

                        known = obligation.Assumptions.Length;
                        if (explained is not null && !explained(obligation.Id))
                            continue;

                        commands.AppendLine("(push)");
                        add(Expr.Not(obligation.Goal));
                        queries.Add(new SmtQuery(commands.ToString(), obligation.Id, [.. obligation.Values.Select(v => (v.Name, v.Value.ToString()))]) { Facts = [.. scope] });
                        commands.Clear().AppendLine("(pop)");
                    }

                    commands.AppendLine("(pop)");
                    scope.RemoveRange(outer, scope.Count - outer);
                }

                foreach (var fact in block.Facts)
                    addFact(fact);
            }

            commands.AppendLine("(pop)");
        }

        Queries = queries.ToImmutable();
        NamedFacts = names.ToImmutable();

        void addFact(Fact fact)
        {
            if (explained is null || fact is { Source: null, Obligations.IsEmpty: true } || fact.Condition == Expr.True)
            {
                add(fact.Condition);
                return;
            }

            var name = $"fact!{names.Count}";
            names.Add(name, fact);
            scope.Add(name);
            commands.AppendLine($"(declare-const {name} Bool)").AppendLine($"(assert (=> {name} {fact.Condition}))");
        }

        void add(Expr formula)
        {
            if (formula != Expr.True)
                commands.AppendLine($"(assert {formula})");
        }

        void collect(Expr expression)
        {
            foreach (var current in expression.DescendantsAndSelf())
            {
                sorts.Add(current.Sort);
                switch (current)
                {
                    case Application application:
                        functions.Add(application.Function);
                        break;

                    case Quantifier quantifier:
                        sorts.UnionWith(quantifier.Variables.Select(v => v.Sort));
                        foreach (var term in quantifier.Triggers.SelectMany(t => t))
                            collect(term);

                        break;
                }
            }
        }
    }

    private static string Print(Sort sort) => IvlPrinter.Quote(sort.ToString());

    /// <summary>A file that the command line of the solver can run.</summary>
    public override string ToString()
        => Header + string.Concat(Queries.Select(q => $"{q.Commands}{q.Check} ; obligation {q.Id}\n"));
}
