// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Text;

namespace Verifier.Ivl;

/// <summary>Writes a program as text. <see cref="IvlParser"/> reads it back.</summary>
public static class IvlPrinter
{
    public static string Print(Expr expression)
    {
        var builder = new StringBuilder();
        Append(builder, expression);
        return builder.ToString();
    }

    public static string Print(IvlProgram program)
    {
        var builder = new StringBuilder();
        builder.Append("(program ").Append(Quote(program.Name)).AppendLine();
        foreach (var datatype in program.Datatypes)
        {
            builder.Append("  (datatype ").Append(Quote(datatype.Sort.ToString()));
            foreach (var constructor in datatype.Constructors)
            {
                builder.Append(" (").Append(Quote(constructor.Name));
                foreach (var field in constructor.Fields)
                    AppendDeclaration(builder.Append(' '), field);

                builder.Append(')');
            }

            builder.AppendLine(")");
        }

        foreach (var function in program.Functions)
        {
            builder.Append("  (function ").Append(Quote(function.Name)).Append(" (").Append(string.Join(" ", function.Parameters.Select(p => Quote(p.ToString()))));
            builder.Append(") ").Append(Quote(function.Result.ToString())).AppendLine(")");
        }

        foreach (var axiom in program.Axioms)
            builder.Append("  (axiom ").Append(Print(axiom)).AppendLine(")");

        foreach (var procedure in program.Procedures)
        {
            builder.Append("  (procedure ").AppendLine(Quote(procedure.Name));
            if (GetInputs(procedure) is { Count: > 0 } inputs)
                builder.Append("    (inputs ").Append(string.Join(" ", inputs.Select(Declare))).AppendLine(")");

            foreach (var block in procedure.Blocks)
            {
                builder.Append("    (block ").AppendLine(Quote(block.Label));
                foreach (var invariant in block.Invariants ?? [])
                {
                    builder.Append("      (invariant ").Append(invariant.Entry?.ToString() ?? "_").Append(' ').Append(invariant.Maintained?.ToString() ?? "_").Append(' ');
                    builder.Append(Print(invariant.Condition)).Append(Print(invariant.Values)).AppendLine(")");
                }

                // A loop head without invariant must be recognized too.
                if (block.Invariants is { Count: 0 })
                    builder.AppendLine("      (invariant _ _ true)");

                foreach (var statement in block.Statements)
                    builder.Append("      ").AppendLine(Print(statement));

                builder.Append("      (goto").Append(string.Concat(block.Successors.Select(s => " " + Quote(s.Label)))).AppendLine("))");
            }

            builder.AppendLine("  )");
        }

        return builder.AppendLine(")").ToString();
    }

    /// <summary>The variables whose value is read before their first assignment in the text.</summary>
    private static List<Variable> GetInputs(Procedure procedure)
    {
        var known = new HashSet<Variable>();
        var inputs = new List<Variable>();
        foreach (var block in procedure.Blocks)
        {
            foreach (var invariant in block.Invariants ?? [])
                read([invariant.Condition, .. invariant.Values.Select(v => v.Value)]);

            foreach (var statement in block.Statements)
            {
                switch (statement)
                {
                    case Assign assign:
                        read([assign.Value]);
                        known.Add(assign.Target);
                        break;

                    case Havoc havoc:
                        known.Add(havoc.Target);
                        break;

                    case Assume assume:
                        read([assume.Condition]);
                        break;

                    case Assert assert:
                        read([assert.Condition, .. assert.Values.Select(v => v.Value)]);
                        break;
                }
            }
        }

        return inputs;

        void read(IEnumerable<Expr> expressions)
            => inputs.AddRange(expressions.SelectMany(e => e.FreeVariables()).Where(known.Add));
    }

    private static string Print(Statement statement) => statement switch
    {
        Assign assign => $"(assign {Declare(assign.Target)} {Print(assign.Value)})",
        Havoc havoc => $"(havoc {Declare(havoc.Target)})",
        Assume assume => $"(assume {Print(assume.Condition)})",
        Assert assert => $"({(assert.IsAssumed ? "assert" : "check")} {assert.Id} {Print(assert.Condition)}{Print(assert.Values)})",
        _ => throw new ArgumentOutOfRangeException(nameof(statement)),
    };

    private static string Print(ImmutableArray<(string Name, Expr Value)> values)
        => string.Concat(values.Select(v => $" ({Quote(v.Name)} {Print(v.Value)})"));

    private static string Declare(Variable variable)
    {
        var builder = new StringBuilder();
        AppendDeclaration(builder, variable);
        return builder.ToString();
    }

    private static void AppendDeclaration(StringBuilder builder, Variable variable)
        => builder.Append('(').Append(Quote(variable.Name)).Append(' ').Append(Quote(variable.Sort.ToString())).Append(')');

    /// <summary>SMT-LIB uses the same rule, so that the names are the same in both texts.</summary>
    public static string Quote(string name)
        => name.Length > 0 && !char.IsDigit(name[0]) && name.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '.' or '!' or '$' or '=' or '<' or '>' or '+' or '-' or '*' or '/' or '@')
            ? name
            : "|" + name.Replace('|', '¦').Replace('\\', '/') + "|";

    private static void Append(StringBuilder builder, Expr expression)
    {
        switch (expression)
        {
            case Literal literal:
                // SMT-LIB has no negative literal.
                if (literal.Text[0] == '-')
                    builder.Append("(- ").Append(literal.Text, 1, literal.Text.Length - 1).Append(')');
                else
                    builder.Append(literal.Text);

                break;

            case Variable variable:
                builder.Append(Quote(variable.Name));
                break;

            case Application { Arguments.IsEmpty: true } constant:
                builder.Append(Quote(constant.Function));
                break;

            case Application application:
                builder.Append('(').Append(Quote(application.Function));
                foreach (var argument in application.Arguments)
                    Append(builder.Append(' '), argument);

                builder.Append(')');
                break;

            case Quantifier quantifier:
                builder.Append(quantifier.IsForAll ? "(forall (" : "(exists (");
                for (int i = 0; i < quantifier.Variables.Length; i++)
                    AppendDeclaration(i == 0 ? builder : builder.Append(' '), quantifier.Variables[i]);

                builder.Append(") ");
                if (quantifier.Triggers.IsEmpty)
                {
                    Append(builder, quantifier.Body);
                }
                else
                {
                    Append(builder.Append("(! "), quantifier.Body);
                    foreach (var trigger in quantifier.Triggers)
                    {
                        builder.Append(" :pattern (");
                        for (int i = 0; i < trigger.Length; i++)
                            Append(i == 0 ? builder : builder.Append(' '), trigger[i]);

                        builder.Append(')');
                    }

                    builder.Append(')');
                }

                builder.Append(')');
                break;
        }
    }
}
