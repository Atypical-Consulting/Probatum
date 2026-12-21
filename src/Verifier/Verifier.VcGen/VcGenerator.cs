// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Verifier.Ivl;

namespace Verifier.VcGen;

/// <summary>
/// Computes the verification condition of a procedure without loop. Each assignment creates a new version of its variable
/// (passification), so that the execution becomes a set of facts. An assertion is checked under the facts of the paths
/// that lead to it, and then it is a fact for what follows.
/// </summary>
public sealed class VcGenerator
{
    private readonly List<Block> _order = [];
    private readonly Dictionary<Block, int> _indexes = [];
    private readonly Dictionary<string, int> _versions = [];
    private readonly ImmutableArray<Variable>.Builder _variables = ImmutableArray.CreateBuilder<Variable>();
    private readonly HashSet<Variable> _declared = [];

    private VcGenerator()
    {
    }

    public static VerificationCondition Generate(Procedure procedure)
    {
        LoopCutter.Cut(procedure);
        return new VcGenerator().Run(procedure);
    }

    private VerificationCondition Run(Procedure procedure)
    {
        Sort(procedure.Blocks[0]);
        _order.Reverse();
        for (int i = 0; i < _order.Count; i++)
            _indexes.Add(_order[i], i);

        // An edge that appears twice is one path.
        var predecessors = _order.Select(_ => new List<int>()).ToList();
        for (int i = 0; i < _order.Count; i++)
        {
            foreach (var successor in _order[i].Successors.Distinct())
                predecessors[_indexes[successor]].Add(i);
        }

        var reached = _order.Select((b, i) => new Variable($"reached!{i}", Verifier.Ivl.Sort.Bool)).ToList();
        _variables.AddRange(reached);

        var blocks = ImmutableArray.CreateBuilder<VcBlock>();
        var ends = new List<(Expr Completed, Dictionary<string, Variable> Versions)>();
        for (int i = 0; i < _order.Count; i++)
        {
            var entry = Expr.True;
            var versions = new Dictionary<string, Variable>();
            if (predecessors[i].Count > 0)
            {
                var incoming = predecessors[i];
                var edges = incoming.Select(_ => new List<Expr>()).ToList();
                foreach (var name in incoming.SelectMany(p => ends[p].Versions.Keys).Distinct())
                {
                    var sort = incoming.Select(p => ends[p].Versions.TryGetValue(name, out var v) ? v.Sort : null).First(s => s is not null)!;
                    var candidates = incoming.Select(p => ends[p].Versions.TryGetValue(name, out var v) ? v : Declare(new Variable(name, sort))).ToList();
                    if (candidates.TrueForAll(c => c.Equals(candidates[0])))
                    {
                        versions.Add(name, candidates[0]);
                        continue;
                    }

                    var merged = CreateVersion(candidates[0], name);
                    versions.Add(name, merged);
                    for (int p = 0; p < incoming.Count; p++)
                        edges[p].Add(Expr.Equal(merged, candidates[p]));
                }

                entry = Expr.Implies(reached[i], Expr.Or(incoming.Select((p, n) => Expr.And([ends[p].Completed, .. edges[n]]))));
            }

            var known = ImmutableArray.CreateBuilder<Fact>();
            var obligations = ImmutableArray.CreateBuilder<Obligation>();
            known.Add(new Fact(reached[i]));
            foreach (var statement in _order[i].Statements)
            {
                switch (statement)
                {
                    case Assign assign:
                        var value = Passify(assign.Value, versions);
                        var target = CreateVersion(assign.Target, assign.Target.Name);
                        versions[assign.Target.Name] = target;
                        known.Add(new Fact(Expr.Equal(target, value)) { Source = assign.Target.Name.StartsWith(Assign.SourcePrefix, StringComparison.Ordinal) ? assign.Target.Name : null });
                        break;

                    case Havoc havoc:
                        versions[havoc.Target.Name] = CreateVersion(havoc.Target, havoc.Target.Name);
                        break;

                    case Assume assume:
                        known.Add(new Fact(Passify(assume.Condition, versions)) { Obligations = assume.Obligations });
                        break;

                    case Assert assert:
                        var goal = Passify(assert.Condition, versions);
                        obligations.Add(new Obligation(assert.Id, known.ToImmutable(), goal, [.. assert.Values.Select(v => (v.Name, Passify(v.Value, versions)))]));
                        if (assert.IsAssumed)
                            known.Add(new Fact(goal) { Obligations = [assert.Id] });

                        break;
                }
            }

            // The facts after the last assertion are only useful to the successors.
            var completed = new Variable($"completed!{i}", Verifier.Ivl.Sort.Bool);
            _variables.Add(completed);
            var facts = known.Where(k => k.Condition != Expr.True).Select(k => k with { Condition = Expr.Implies(completed, k.Condition) }).ToImmutableArray();
            ends.Add((completed, versions));

            var ancestors = predecessors[i].Aggregate(ImmutableSortedSet<int>.Empty, (set, p) => set.Union(blocks[p].Ancestors).Add(p));
            blocks.Add(new VcBlock(reached[i], entry, facts, ancestors, obligations.ToImmutable()));
        }

        return new VerificationCondition(_variables.ToImmutable(), blocks.ToImmutable());
    }

    /// <summary>Adds the blocks in reverse topological order. The procedures are too long for a recursion.</summary>
    private void Sort(Block entry)
    {
        var visited = new HashSet<Block> { entry };
        var pending = new Stack<(Block Block, int Next)>();
        pending.Push((entry, 0));
        while (pending.Count > 0)
        {
            var (block, next) = pending.Pop();
            if (next == block.Successors.Count)
            {
                _order.Add(block);
                continue;
            }

            pending.Push((block, next + 1));
            if (visited.Add(block.Successors[next]))
                pending.Push((block.Successors[next], 0));
        }
    }

    private Expr Passify(Expr expression, Dictionary<string, Variable> versions)
    {
        return Rewrite(expression, ImmutableHashSet<string>.Empty);

        Expr Rewrite(Expr expression, ImmutableHashSet<string> bound)
            => expression.Rewrite(e => e switch
            {
                Variable variable => bound.Contains(variable.Name) ? null : versions.TryGetValue(variable.Name, out var version) ? version : Declare(variable),
                Quantifier quantifier when quantifier.Variables.Any(v => !bound.Contains(v.Name)) => Rewrite(quantifier, bound.Union(quantifier.Variables.Select(v => v.Name))),
                _ => null,
            });
    }

    private Variable CreateVersion(Variable variable, string name)
    {
        _versions.TryGetValue(name, out int version);
        _versions[name] = version + 1;
        return Declare(new Variable($"{name}@{version + 1}", variable.Sort));
    }

    private Variable Declare(Variable variable)
    {
        if (_declared.Add(variable))
            _variables.Add(variable);

        return variable;
    }
}
