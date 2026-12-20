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
public sealed record SmtQuery(string Commands, int Id, ImmutableArray<(string Name, string Term)> Values);

/// <summary>What the solver receives for a program: a common part, then one query for each obligation.</summary>
public sealed class SmtScript
{
    public string Header { get; }
    public ImmutableArray<SmtQuery> Queries { get; }

    /// <param name="seed">The random seed of the solver. It is constant, except in the tests that check the stability of the proofs.</param>
    /// <param name="excludedAxiom">For the tests: an axiom of the prelude to leave out.</param>
    public SmtScript(IvlProgram program, long resourceLimit, int seed = 0, string? excludedAxiom = null)
    {
        var conditions = program.Procedures.Select(p => (p.Name, Condition: VcGenerator.Generate(p))).ToList();
        var expressions = program.Axioms.Concat(conditions.SelectMany(c => c.Condition.Blocks).SelectMany(
            b => b.Facts.Add(b.Entry).Concat(b.Obligations.SelectMany(o => o.Assumptions.Add(o.Goal).Concat(o.Values.Select(v => v.Value)))))).ToList();

        var sorts = new HashSet<Sort>();
        var functions = new HashSet<string>();
        foreach (var expression in expressions)
            collect(expression);

        sorts.UnionWith(program.Functions.SelectMany(f => f.Parameters.Add(f.Result)));
        sorts.UnionWith(program.Datatypes.SelectMany(d => d.Constructors).SelectMany(c => c.Fields).Select(f => f.Sort));
        sorts.UnionWith(conditions.SelectMany(c => c.Condition.Variables).Select(v => v.Sort));

        var (declarations, axioms) = Prelude.Instance.Instantiate(sorts, functions, [.. program.Datatypes.Select(d => d.Sort.ToString())], excludedAxiom);
        var header = new StringBuilder();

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

        var queries = ImmutableArray.CreateBuilder<SmtQuery>();
        var commands = new StringBuilder();
        foreach (var (name, condition) in conditions)
        {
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
                    foreach (var obligation in block.Obligations)
                    {
                        foreach (var assumption in obligation.Assumptions.Skip(known))
                            add(assumption);

                        known = obligation.Assumptions.Length;
                        commands.AppendLine("(push)");
                        add(Expr.Not(obligation.Goal));
                        queries.Add(new SmtQuery(commands.ToString(), obligation.Id, [.. obligation.Values.Select(v => (v.Name, v.Value.ToString()))]));
                        commands.Clear().AppendLine("(pop)");
                    }

                    commands.AppendLine("(pop)");
                }

                foreach (var fact in block.Facts)
                    add(fact);
            }

            commands.AppendLine("(pop)");
        }

        Queries = queries.ToImmutable();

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
        => Header + string.Concat(Queries.Select(q => $"{q.Commands}(check-sat) ; obligation {q.Id}\n"));
}
