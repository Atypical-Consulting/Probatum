// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Text;
using Verifier.Ivl;

namespace Verifier.Smt;

/// <summary>
/// The axioms of <c>Prelude.smt2</c>. The sorts and the functions that a text mentions select the templates to
/// instantiate, like <c>Seq&lt;Int&gt;</c> or <c>seq.length&lt;Int&gt;</c>.
/// </summary>
public sealed class Prelude
{
    private static readonly Lazy<Prelude> s_instance = new(() => new Prelude());

    private readonly List<SExpr> _common = [];
    private readonly Dictionary<string, Template> _templates = [];
    private readonly Dictionary<string, (ImmutableArray<string> Parameters, string Result)> _functions = [];
    private readonly HashSet<string> _sorts = ["Bool", "Int", "Real"];

    private sealed record Template(string Name, ImmutableArray<string> Parameters, ImmutableArray<SExpr> Items);

    private Prelude()
    {
        using var stream = typeof(Prelude).Assembly.GetManifestResourceStream("Prelude.smt2")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        foreach (var item in SExpr.Parse(reader.ReadToEnd()))
        {
            if (item.Head != "template")
            {
                _common.Add(item);
                Register(item, template: null);
                continue;
            }

            var template = new Template(item.Items[1].Atom!, [.. item.Items[2].Items.Select(p => p.Atom!)], [.. item.Items.Skip(3)]);
            foreach (var member in template.Items)
                Register(member, template);
        }
    }

    public static Prelude Instance => s_instance.Value;

    public ImmutableArray<string> AxiomNames
        => [.. _common.Concat(_templates.Values.Distinct().SelectMany(t => t.Items)).Where(i => i.Head == "axiom").Select(i => i.Items[1].Atom!)];

    private void Register(SExpr item, Template? template)
    {
        var name = item.Items[1].Atom!;
        if (template is not null && item.Head is ("sort" or "function"))
            _templates[GetBaseName(name)] = template;

        switch (item.Head)
        {
            case "sort" or "datatype" when template is null:
                _sorts.Add(name);
                foreach (var constructor in item.Items.Skip(2))
                {
                    _functions.Add(constructor.Head!, ([], name));
                    foreach (var field in constructor.Items.Skip(1))
                        _functions.Add(field.Head!, ([], field.Items[1].Atom!));
                }

                break;

            case "function" or "define":
                _functions.Add(GetBaseName(name), (template?.Parameters ?? [], item.Items[3].Atom!));
                break;
        }
    }

    /// <summary>The sort of the result of a function of the prelude, or null when there is no such function.</summary>
    public Sort? GetResultSort(string function)
    {
        if (!_functions.TryGetValue(GetBaseName(function), out var signature))
            return null;

        var arguments = IsGeneric(function) ? IvlParser.ParseSort(function).Arguments : [];
        return IvlParser.ParseSort(Substitute(signature.Result, signature.Parameters, arguments));
    }

    /// <summary>
    /// The text of the common axioms and of the templates that are used, directly or by another template.
    /// </summary>
    /// <param name="usedSorts">The sorts that the proof uses.</param>
    /// <param name="usedFunctions">The functions that the proof uses, with the ones that it declares.</param>
    /// <param name="datatypes">The sorts that the proof declares. The other ones that are unknown are declared as opaque.</param>
    /// <param name="excludedAxiom">For the tests: an axiom to leave out.</param>
    /// <returns>The declarations of the sorts, and the rest, which can also use the datatypes of the proof.</returns>
    public (string Sorts, string Axioms) Instantiate(IEnumerable<Sort> usedSorts, IEnumerable<string> usedFunctions, ImmutableHashSet<string> datatypes, string? excludedAxiom = null)
    {
        var sorts = new StringBuilder();
        var functions = new StringBuilder();
        var axioms = new StringBuilder();
        var known = new HashSet<string>(_sorts);
        known.UnionWith(datatypes);
        var pending = new Queue<string>([.. usedSorts.Select(s => s.ToString()), .. usedFunctions.Where(IsGeneric)]);
        foreach (var item in _common)
            append(item, [], []);

        while (pending.Count > 0)
        {
            var name = pending.Dequeue();
            if (!IsGeneric(name))
            {
                if (known.Add(name))
                    sorts.AppendLine($"(declare-sort {IvlPrinter.Quote(name)} 0)");

                continue;
            }

            var arguments = IvlParser.ParseSort(name).Arguments;
            var template = _templates.TryGetValue(GetBaseName(name), out var found) ? found : throw new ArgumentException($"'{name}' is not declared.");
            if (!known.Add($"template {template.Name} {string.Join(" ", arguments)}"))
                continue;

            foreach (var argument in arguments)
                pending.Enqueue(argument.ToString());

            foreach (var item in template.Items)
                append(item, template.Parameters, arguments);
        }

        return (sorts.ToString(), functions.Append(axioms).ToString());

        void append(SExpr item, ImmutableArray<string> parameters, ImmutableArray<Sort> arguments)
        {
            switch (item.Head)
            {
                case "sort":
                    sorts.Append("(declare-sort ").Append(print(item.Items[1])).AppendLine(" 0)");
                    break;

                case "datatype":
                    sorts.Append("(declare-datatypes ((").Append(print(item.Items[1])).Append(" 0)) ((").Append(string.Join(" ", item.Items.Skip(2).Select(print))).AppendLine(")))");
                    break;

                case "function":
                    functions.Append("(declare-fun ").Append(string.Join(" ", item.Items.Skip(1).Select(print))).AppendLine(")");
                    break;

                case "define":
                    functions.Append("(define-fun ").Append(string.Join(" ", item.Items.Skip(1).Select(print))).AppendLine(")");
                    break;

                case "axiom" when item.Items[1].Atom != excludedAxiom:
                    axioms.Append("(assert ").Append(print(item.Items[2])).AppendLine(")");
                    break;
            }

            string print(SExpr expression)
            {
                if (expression.Atom is not { } atom)
                    return $"({string.Join(" ", expression.Items.Select(print))})";

                if (char.IsDigit(atom[0]) || atom[0] == ':')
                    return atom;

                var name = Substitute(atom, parameters, arguments);
                if (IsGeneric(name))
                    pending.Enqueue(name);

                return IvlPrinter.Quote(name);
            }
        }
    }

    private static bool IsGeneric(string name) => char.IsLetter(name[0]) && name[name.Length - 1] == '>';

    private static string GetBaseName(string name) => IsGeneric(name) ? name.Substring(0, name.IndexOf('<')) : name;

    private static string Substitute(string name, ImmutableArray<string> parameters, ImmutableArray<Sort> arguments)
    {
        return !parameters.IsEmpty && (IsGeneric(name) || parameters.Contains(name)) ? substitute(IvlParser.ParseSort(name)).ToString() : name;

        Sort substitute(Sort sort)
            => parameters.IndexOf(sort.Name) is >= 0 and var index ? arguments[index] : new Sort(sort.Name, [.. sort.Arguments.Select(substitute)]);
    }
}
