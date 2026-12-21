// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;

namespace Verifier.Ivl;

/// <summary>Reads the text that <see cref="IvlPrinter"/> writes.</summary>
/// <param name="externalFunctions">Gives the result sort of the functions that the program does not declare.</param>
public sealed class IvlParser(Func<string, Sort?> externalFunctions)
{
    private readonly Dictionary<string, Sort> _functions = [];
    private readonly Dictionary<string, Variable> _variables = [];

    public static Sort ParseSort(string text)
    {
        int open = text.IndexOf('<');
        if (open < 0)
            return new Sort(text);

        if (text[text.Length - 1] != '>')
            throw new FormatException($"'{text}' is not a sort.");

        var arguments = ImmutableArray.CreateBuilder<Sort>();
        int depth = 0, start = open + 1;
        for (int i = start; i < text.Length; i++)
        {
            if (text[i] == '<')
            {
                depth++;
            }
            else if (depth == 0 && (text[i] == ',' || i == text.Length - 1))
            {
                arguments.Add(ParseSort(text.Substring(start, i - start)));
                start = i + 1;
            }
            else if (text[i] == '>')
            {
                depth--;
            }
        }

        return new Sort(text.Substring(0, open), arguments.ToImmutable());
    }

    public IvlProgram Parse(string text)
    {
        var root = SExpr.Parse(text) is [{ Head: "program" } single] ? single : throw new FormatException("A program is expected.");
        var program = new IvlProgram { Name = root.Items[1].Atom! };
        foreach (var item in root.Items.Skip(2))
        {
            switch (item.Head)
            {
                case "datatype":
                    var sort = ParseSort(item.Items[1].Atom!);
                    var constructors = item.Items.Skip(2).Select(c => new Constructor(c.Items[0].Atom!, [.. c.Items.Skip(1).Select(ParseDeclaration)])).ToImmutableArray();
                    foreach (var constructor in constructors)
                    {
                        _functions.Add(constructor.Name, sort);
                        _functions.Add("is-" + constructor.Name, Sort.Bool);
                        foreach (var field in constructor.Fields)
                            _functions.Add(field.Name, field.Sort);
                    }

                    program.Datatypes.Add(new Datatype(sort, constructors));
                    break;

                case "function":
                    var function = new Function(item.Items[1].Atom!, [.. item.Items[2].Items.Select(p => ParseSort(p.Atom!))], ParseSort(item.Items[3].Atom!));
                    _functions.Add(function.Name, function.Result);
                    program.Functions.Add(function);
                    break;

                case "axiom":
                    program.Axioms.Add(ParseExpression(item.Items[1]));
                    break;

                case "procedure":
                    program.Procedures.Add(ParseProcedure(item));
                    break;

                default:
                    throw new FormatException($"Unexpected '{item}'.");
            }
        }

        return program;
    }

    private Procedure ParseProcedure(SExpr item)
    {
        _variables.Clear();
        var procedure = new Procedure(item.Items[1].Atom!);
        var sources = item.Items.Skip(2).Where(i => i.Head == "block").ToList();
        foreach (var input in item.Items.Where(i => i.Head == "inputs").SelectMany(i => i.Items.Skip(1)))
            ParseVariable(input);

        procedure.Blocks.AddRange(sources.Select(b => new Block(b.Items[1].Atom!)));
        foreach (var (block, source) in procedure.Blocks.Zip(sources, (b, s) => (b, s)))
        {
            foreach (var statement in source.Items.Skip(2))
            {
                var operands = statement.Items;
                switch (statement.Head)
                {
                    case "invariant":
                        block.Invariants ??= [];
                        block.Invariants.Add(new Invariant(ParseExpression(operands[3]), ParseId(operands[1]), ParseId(operands[2]), ParseValues(operands.Skip(4))));
                        break;

                    case "assign":
                        // The value is read first: it cannot use a variable that is declared here.
                        block.Statements.Add(new Assign(ParseVariable(operands[1]), ParseExpression(operands[2])));
                        break;

                    case "havoc":
                        block.Statements.Add(new Havoc(ParseVariable(operands[1])));
                        break;

                    case "assume":
                        block.Statements.Add(new Assume(ParseExpression(operands[1])));
                        break;

                    case "assert" or "check":
                        block.Statements.Add(new Assert(ParseExpression(operands[2]), ParseId(operands[1])!.Value, ParseValues(operands.Skip(3))) { IsAssumed = operands[0].Atom == "assert" });
                        break;

                    case "goto":
                        block.Successors.AddRange(operands.Skip(1).Select(o => procedure.Blocks.Single(b => b.Label == o.Atom)));
                        break;

                    default:
                        throw new FormatException($"Unexpected '{statement}'.");
                }
            }
        }

        return procedure;
    }

    private static int? ParseId(SExpr expression)
        => expression.Atom == "_" ? null : int.Parse(expression.Atom!, CultureInfo.InvariantCulture);

    private ImmutableArray<(string, Expr)> ParseValues(IEnumerable<SExpr> values)
        => [.. values.Select(v => (v.Items[0].Atom!, ParseExpression(v.Items[1])))];

    private static Variable ParseDeclaration(SExpr expression) => new(expression.Items[0].Atom!, ParseSort(expression.Items[1].Atom!));

    private Variable ParseVariable(SExpr expression)
    {
        var variable = ParseDeclaration(expression);
        _variables[variable.Name] = variable;
        return variable;
    }

    private Expr ParseExpression(SExpr expression)
    {
        if (expression.Atom is { } atom)
        {
            return atom is "true" or "false" ? Expr.Bool(atom == "true")
                : _variables.TryGetValue(atom, out var variable) ? variable
                : BigInteger.TryParse(atom, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? Expr.Int(value)
                : TryParseReal(atom, out var real) ? Expr.Real(real)
                : Expr.Apply(atom, GetResult(atom));
        }

        var items = expression.Items;
        switch (expression.Head)
        {
            case "-" when items is [_, { Atom: { } literal }] && BigInteger.TryParse(literal, NumberStyles.None, CultureInfo.InvariantCulture, out var value):
                return Expr.Int(-value);

            case "-" when items is [_, { Atom: { } literal }] && TryParseReal(literal, out var real):
                return Expr.Real(-real);

            case "forall" or "exists":
                var variables = items[1].Items.Select(ParseVariable).ToImmutableArray();
                var body = items[2].Head == "!" ? items[2].Items[1] : items[2];
                var triggers = items[2].Head == "!" ? items[2].Items.Skip(2).Where(t => t.Atom != ":pattern").Select(t => t.Items.Select(ParseExpression).ToImmutableArray()).ToImmutableArray() : [];
                return expression.Head == "forall" ? Expr.ForAll(variables, ParseExpression(body), triggers) : Expr.Exists(variables, ParseExpression(body), triggers);

            case { } function:
                var arguments = items.Skip(1).Select(ParseExpression).ToImmutableArray();
                return Expr.Apply(function, function switch
                {
                    "ite" => arguments[1].Sort,
                    "+" or "-" or "*" => arguments[0].Sort,
                    _ => GetResult(function),
                }, arguments);

            default:
                throw new FormatException($"'{expression}' is not an expression.");
        }
    }

    /// <summary>The printer only writes the values of <c>decimal</c>.</summary>
    private static bool TryParseReal(string text, out decimal value)
        => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && text.IndexOf('.') > 0 && char.IsDigit(text[0]);

    private Sort GetResult(string function) => function switch
    {
        "div" or "mod" => Sort.Int,
        "/" => Sort.Real,
        "not" or "and" or "or" or "=>" or "=" or "<" or "<=" => Sort.Bool,
        _ => _functions.TryGetValue(function, out var sort) ? sort : externalFunctions(function) ?? throw new FormatException($"'{function}' is not declared."),
    };
}
