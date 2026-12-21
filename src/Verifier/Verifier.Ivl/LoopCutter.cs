// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;

namespace Verifier.Ivl;

/// <summary>
/// Replaces the loops by their invariants: they are proven when the loop is entered and at the end of an iteration, and
/// the head of the loop is an arbitrary state where they hold. The graph that remains has no cycle.
/// </summary>
public static class LoopCutter
{
    public static void Cut(Procedure procedure)
    {
        var predecessors = procedure.Blocks.ToDictionary(b => b, _ => new List<Block>());
        foreach (var block in procedure.Blocks)
        {
            foreach (var successor in block.Successors)
                predecessors[successor].Add(block);
        }

        // The analysis uses the original graph, where the outer loops still contain the inner ones.
        var loops = procedure.Blocks.Where(b => b.Invariants is not null).Select(head => (Head: head, Body: GetBody(procedure.Blocks[0], head, predecessors))).ToList();
        foreach (var (head, body) in loops)
        {
            foreach (var predecessor in predecessors[head].Distinct())
            {
                bool isBackEdge = body.Contains(predecessor);
                var edge = new Block($"{predecessor.Label}->{head.Label}");
                foreach (var invariant in head.Invariants!)
                {
                    if ((isBackEdge ? invariant.Maintained : invariant.Entry) is { } id)
                        edge.Statements.Add(new Assert(invariant.Condition, id, invariant.Values));
                }

                if (!isBackEdge)
                    edge.Successors.Add(head);

                procedure.Blocks.Add(edge);
                for (int i = 0; i < predecessor.Successors.Count; i++)
                {
                    if (predecessor.Successors[i] == head)
                        predecessor.Successors[i] = edge;
                }
            }

            var modified = procedure.Blocks.Where(body.Contains).SelectMany(b => b.Statements)
                .Select(s => s switch { Assign assign => assign.Target, Havoc havoc => havoc.Target, _ => null })
                .OfType<Variable>()
                .Distinct();

            head.Statements.InsertRange(0, [.. modified.Select(v => new Havoc(v)), .. head.Invariants!.Select(i => new Assume(i.Condition) { Obligations = i is { Entry: { } entry, Maintained: { } maintained } ? [entry, maintained] : [] })]);
        }

        foreach (var (head, _) in loops)
            head.Invariants = null;
    }

    /// <summary>The blocks from which the execution can come back to the head without leaving the loop.</summary>
    private static HashSet<Block> GetBody(Block entry, Block head, Dictionary<Block, List<Block>> predecessors)
    {
        // An edge comes back when its origin is only reached through the head. The one that enters an inner loop is also on
        // a cycle, the one of the outer loop.
        var reachable = Visit([entry], b => b.Successors);
        var before = entry == head ? [] : Visit([entry], b => b.Successors.Where(s => s != head));
        var ends = predecessors[head].Where(p => reachable.Contains(p) && !before.Contains(p)).ToList();

        // Nothing comes back to the head of a loop that always exits.
        if (ends.Count == 0)
            return [];

        var body = Visit(ends, b => b == head ? [] : predecessors[b]);
        body.IntersectWith(reachable);
        return body;
    }

    private static HashSet<Block> Visit(IEnumerable<Block> starts, Func<Block, IEnumerable<Block>> next)
    {
        var visited = new HashSet<Block>(starts);
        var pending = new Stack<Block>(visited);
        while (pending.Count > 0)
        {
            foreach (var block in next(pending.Pop()))
            {
                if (visited.Add(block))
                    pending.Push(block);
            }
        }

        return visited;
    }
}
