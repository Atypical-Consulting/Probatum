// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text;

namespace Verifier.Acceptance;

/// <summary>
/// Writes a random method whose parameters have known values, and conditions about its last state. The text can have errors:
/// the compiler refuses a constant that overflows or a case that is never reached, and the test then drops the program.
/// </summary>
internal sealed class ProgramGenerator(int seed)
{
    /// <summary>The types that the programs use, in a file of their own.</summary>
    public const string Declarations = """
        #nullable enable
        public enum Color { Red, Green, Blue = 5 }

        public closed record Figure
        {
            public sealed record Dot : Figure;
            public sealed record Circle(int Radius) : Figure;
            public sealed record Box(int Width, long Height) : Figure;
            public sealed record Twice(Figure? Inner, int? Tag) : Figure;
        }

        public class Node
        {
            public int Value;
            public Node? Next;
            public byte Small;
            public double Weight;
        }

        public class Leaf : Node
        {
            public int Extra;
        }

        public static class Elements
        {
            public static System.Collections.Generic.IEnumerable<int> Even(Node? node, int count)
                requires 0 <= count && count <= 5
                ensures result.Length <= count
                ensures forall i in 0..result.Length => result[i] == 2 * i
            {
                for (int k = 0; k < count; k++)
                    invariant 0 <= k && k <= count && result.Length == k
                    invariant forall i in 0..k => result[i] == 2 * i
                {
                    if (node != null && node.Value == 3)
                        yield break;

                    yield return 2 * k;
                }
            }

            /// <summary>Gives the same object twice, and changes it in between and at the end.</summary>
            public static System.Collections.Generic.IEnumerable<Node> Changing()
                ensures result.Length == 2
                ensures result[0] == result[1] && fresh(result[0])
            {
                var node = new Node();
                node.Value = 1;
                yield return node;
                node.Value = 7;
                yield return node;
                node.Value = 9;
            }
        }

        public static class Windows
        {
            public static void Set(System.Span<int> s, int value)
                modifies s
                ensures forall i in 0..s.Length => s[i] == value
                decreases s.Length
            {
                if (s.IsEmpty)
                    return;

                s[0] = value;
                Set(s[1..], value);
            }

            public static pure int First(System.ReadOnlySpan<int> s)
                reads s
                => s.IsEmpty ? -1 : s[0];
        }
        """;

    private static readonly string[] s_integers = ["int", "int", "int", "long", "byte", "sbyte", "short", "ushort", "uint", "ulong", "char"];
    private static readonly string[] s_nullables = ["int?", "byte?", "long?", "bool?", "double?", "decimal?", "Color?"];
    private static readonly string[] s_tuples = ["(int, int)", "(byte, long)", "(int?, string?)", "(double, int)", "(short, (int, bool))"];

    private static readonly string[] s_types =
        [.. s_integers, "bool", "bool", "double", "float", "decimal", "string?", "Color", .. s_nullables, .. s_tuples, "Figure?", "Figure?", "Node?", "int[]"];

    private readonly Random _random = new(seed);
    private readonly List<(string Name, string Type)> _variables = [];
    private readonly StringBuilder _body = new();
    private int _names;

    /// <summary>A condition is evaluated by the machine, and has the same value in a contract: it has no rounding and no wrapping.</summary>
    private bool _isCondition;

    public List<(string Name, string Type, string Value)> Parameters { get; } = [];
    public string Body => _body.ToString();
    public List<string> Conditions { get; } = [];

    /// <summary>The variables of the last state whose value has a literal.</summary>
    public List<(string Name, string Type)> Observed { get; } = [];

    public void Generate()
    {
        for (int i = _random.Next(1, 4); i > 0; i--)
        {
            var type = Pick([.. s_integers, "bool", "double", "float", "string?", "Color", "int?", "bool?", "byte?"]);
            var name = NewName("p");
            Parameters.Add((name, type, Literal(type)));
            _variables.Add((name, type));
        }

        for (int i = _random.Next(3, 8); i > 0; i--)
            Statement(depth: 2);

        Observed.AddRange(_variables.Where(v => IsNumber(v.Type) || v.Type is "bool" or "string?" or "Color" || s_nullables.Contains(v.Type)));
        _isCondition = true;
        for (int i = 0; i < 6; i++)
            Conditions.Add(Expression("bool", 3));
    }

    private T Pick<T>(params IReadOnlyList<T> items) => items[_random.Next(items.Count)];
    private bool Chance(int percent) => _random.Next(100) < percent;
    private string NewName(string prefix) => prefix + _names++;
    private void Line(string text) => _body.Append(text).Append('\n');

    #region Statements

    private void Block(int depth)
    {
        int count = _variables.Count;
        Line("{");
        for (int i = _random.Next(1, 3); i > 0; i--)
            Statement(depth - 1);

        Line("}");
        _variables.RemoveRange(count, _variables.Count - count);
    }

    private void Statement(int depth)
    {
        int scope = _variables.Count;
        switch (_random.Next(depth > 0 ? 28 : 11))
        {
            case 5 or 6 when TryVariable(_ => true, out var assigned):
                Line($"{assigned.Name} = {Expression(assigned.Type, 3)};");
                break;

            case 7 or 8 when TryVariable(t => IsNumber(t) || t is "int?" or "byte?" or "double?" or "decimal?", out var changed):
                Line(Chance(30) ? $"{changed.Name}{Pick("++", "--")};" : $"{changed.Name} {Pick("+=", "-=", "*=")} {Expression(changed.Type.TrimEnd('?'), 2)};");
                break;

            case 9 when TryVariable(t => t == "Node?", out var node):
                Line($"if ({node.Name} != null) {node.Name}.{Pick($"Value = {Expression("int", 2)}", $"Small = {Expression("byte", 2)}", $"Next = {Expression("Node?", 2)}", $"Weight = {Expression("double", 2)}", "Value++", "Small += 7")};");
                break;

            case 9 or 10 when TryVariable(t => t == "int[]", out var array):
                Line($"{array.Name}[{_random.Next(3)}] {Pick("=", "+=")} {Expression("int", 2)};");
                break;

            case 11 or 12 or 13:
                Line($"if ({Expression("bool", 3)})");
                Block(depth);
                if (Chance(60))
                {
                    Line("else");
                    Block(depth);
                }

                break;

            case 14:
                var index = NewName("i");
                Line($"for (int {index} = 0; {index} < {_random.Next(1, 4)}; {index}++)");
                Block(depth);
                break;

            case 15 or 16:
                Switch(depth);
                break;

            case 17 or 18:
                Line("try");
                Line("{");
                Statement(depth - 1);
                Line($"if ({Condition(2)}) throw new {Pick("InvalidOperationException", "ArgumentException")}();");
                Line("}");
                _variables.RemoveRange(scope, _variables.Count - scope);
                bool isCaught = Chance(80);
                if (isCaught)
                {
                    Line($"catch ({Pick("InvalidOperationException", "Exception", "ArgumentException")}){(Chance(20) ? $" when ({Expression("bool", 1)})" : "")}");
                    Block(depth);
                }

                if (!isCaught || Chance(40))
                {
                    Line("finally");
                    Block(depth);
                }

                break;

            case 19 when TryVariable(s_tuples.Contains, out var tuple):
                var parts = GetParts(tuple.Type);
                var names = parts.Select(_ => NewName("d")).ToArray();
                if (tuple.Type == "(int, int)" && Chance(60))
                {
                    parts = [Pick("int", "long", "double"), Pick("int", "decimal", "int?")];
                    Line($"({parts[0]} {names[0]}, {parts[1]} {names[1]}) = {tuple.Name};");
                }
                else
                {
                    Line($"var ({string.Join(", ", names)}) = {tuple.Name};");
                }

                _variables.AddRange(names.Zip(parts));
                break;

            case 20:
                LocalFunction();
                break;

            case 21 when TryVariable(t => t == "int[]", out var items):
                var item = NewName("x");
                Line($"foreach ({Pick("int", "int", "long", "double", "decimal")} {item} in {items.Name})");
                Line("{");
                if (TryVariable(t => t is "long" or "bool", out var sum))
                    Line(sum.Type == "long" ? $"{sum.Name} += (long){item};" : $"{sum.Name} |= {item} > 1;");

                Line("}");
                break;

            case 22 when TryVariable(t => t.EndsWith('?'), out var target):
                Line($"{target.Name} ??= {Expression(s_nullables.Contains(target.Type) ? target.Type[..^1] : target.Type, 2)};");
                break;

            case 23:
                Line("unchecked");
                Line("{");
                Statement(0);
                Line("}");
                _variables.RemoveRange(scope, _variables.Count - scope);
                break;

            case 24:
                var element = NewName("x");
                Line($"foreach ({Pick("int", "long", "decimal")} {element} in Elements.Even({(TryVariable(t => t == "Node?", out var read) ? read.Name : "null")}, {_random.Next(5)}))");
                Line("{");
                if (TryVariable(t => t is "long" or "bool", out var total))
                    Line(total.Type == "long" ? $"{total.Name} += (long){element};" : $"{total.Name} = {element} > 1;");

                Statement(0);
                Line("}");
                _variables.RemoveRange(scope, _variables.Count - scope);
                break;

            case 25:
                var (kept, count, given) = (NewName("v"), NewName("v"), NewName("x"));
                Line($"Node? {kept} = null;");
                Line($"int {count} = 0;");
                Line($"foreach (Node {given} in Elements.Changing())");
                Line("{");
                Line($"if ({kept} != null) {count} = {kept}.Value;");
                Line($"{kept} = {given};");
                Line(Pick("", $"{given}.Value += 2;", "break;"));
                Line("}");
                _variables.AddRange([(kept, "Node?"), (count, "int")]);
                break;

            case 26 or 27 when TryVariable(t => t == "int[]", out var storage):
                Spans(storage.Name);
                break;

            default:
                var type = Pick(s_types);
                var name = NewName("v");
                Line($"{type} {name} = {Expression(type, 3)};");
                _variables.Add((name, type));
                break;
        }
    }

    /// <summary>Writes through windows that can overlap, and what they contain at the end.</summary>
    private void Spans(string array)
    {
        var (first, second) = (NewName("w"), NewName("w"));
        Line($"System.Span<int> {first} = {window()};");
        Line($"System.Span<int> {second} = {Pick(window(), part(first))};");
        for (int i = _random.Next(1, 5); i > 0; i--)
        {
            var (target, source) = Chance(50) ? (first, second) : (second, first);
            Line(_random.Next(9) switch
            {
                0 or 1 => $"{target}[{index()}] = {_random.Next(-9, 9)};",
                2 => $"{array}[{_random.Next(3)}] = {_random.Next(-9, 9)};",
                3 => $"{target}{Pick("", ".Slice(1)", "[..1]")}.Fill({_random.Next(-9, 9)});",
                4 => $"{target}{Pick("", "[^1..]")}.Clear();",
                5 => $"{source}.CopyTo({target});",
                6 => $"Windows.Set({Pick(target, part(target))}, {_random.Next(-9, 9)});",
                7 => $"({target}[0], {target}[^1]) = ({source}[^1], {target}[0]);",
                _ => $"{target} = {part(source)};",
            });
        }

        foreach (var read in new[] { $"{first}[{index()}]", $"{second}.Length", $"Windows.First({second})", $"{array}[{_random.Next(3)}]", $"{first}.ToArray()[0]" }.Where(_ => Chance(60)))
        {
            var value = NewName("v");
            Line($"int {value} = {read};");
            _variables.Add((value, "int"));
        }

        string index() => Pick("0", "0", "1", "2", "^1", "^2");
        string window() => Pick(array, $"{array}.AsSpan()", $"{array}.AsSpan({_random.Next(3)})", $"new System.Span<int>({array}, {_random.Next(2)}, {_random.Next(1, 3)})", "[1, 2, 3]", "stackalloc int[] { 4, 5 }");
        string part(string span) => Pick($"{span}[1..]", $"{span}[..^1]", $"{span}.Slice(0, {_random.Next(1, 3)})", $"{span}.Slice(1)");
    }

    private void Switch(int depth)
    {
        var type = Pick("int", "Figure?", "int?", "string?", "Color", "double", "byte", "Node?", "(int, int)");
        Line($"switch ({Expression(type, 2)})");
        Line("{");
        for (int i = _random.Next(1, 4); i > 0; i--)
        {
            // Without a condition, a case can hide the next ones.
            Line($"case {Pattern(type, i == 1 ? 2 : 1)}{(i > 1 && Chance(70) ? $" when {Expression("bool", 2)}" : "")}:");
            Block(depth);
            Line("break;");
        }

        if (Chance(50))
        {
            Line("default:");
            Block(depth);
            Line("break;");
        }

        Line("}");
    }

    /// <summary>A local function that captures the variables, and its call.</summary>
    private void LocalFunction()
    {
        int scope = _variables.Count;
        var (name, parameter, type, result) = (NewName("F"), NewName("q"), Pick(s_types), Pick(s_types));
        Line($"{result} {name}({type} {parameter})");
        Line("{");
        _variables.Add((parameter, type));
        if (Chance(50))
            Line($"if ({Expression("bool", 2)}) return {Expression(result, 2)};");

        Statement(0);
        Line($"return {Expression(result, 2)};");
        Line("}");
        _variables.RemoveRange(scope, _variables.Count - scope);
        var variable = NewName("v");
        Line($"{result} {variable} = {name}({Expression(type, 2)});");
        _variables.Add((variable, result));
    }

    #endregion

    #region Expressions

    private static bool IsNumber(string type) => s_integers.Contains(type) || IsReal(type);
    private static bool IsReal(string type) => type is "double" or "float" or "decimal";

    private static string[] GetParts(string tuple) => tuple switch
    {
        "(int, int)" => ["int", "int"],
        "(byte, long)" => ["byte", "long"],
        "(int?, string?)" => ["int?", "string?"],
        "(double, int)" => ["double", "int"],
        _ => ["short", "(int, bool)"],
    };

    private bool TryVariable(Func<string, bool> isType, out (string Name, string Type) variable)
    {
        var candidates = _variables.Where(v => isType(v.Type)).ToList();
        variable = candidates.Count == 0 ? default : Pick(candidates);
        return candidates.Count > 0;
    }

    private string Literal(string type)
    {
        switch (type)
        {
            case "bool":
                return Pick("true", "false");
            case "string?":
                return Pick("null", "\"\"", "\"a\"", "\"bc\"");
            case "char":
                return Pick("'a'", "'0'", "'\\0'", "'\\uffff'");
            case "Color":
                return Pick("Color.Red", "Color.Green", "Color.Blue");
            case "double":
                return Pick("0.0", "1.0", "0.1", "-2.5", "1e300", "3.0", "100.0", "255.9", "double.NaN", "double.PositiveInfinity", "16777217.0");
            case "float":
                return Pick("0f", "1f", "0.1f", "-2.5f", "16777216f", "3e38f", "float.NaN");
            case "decimal":
                return Pick("0m", "1m", "0.1m", "-2.5m", "3m", "100.25m");
            case "Figure?":
                return Pick("null", "new Figure.Dot()", $"new Figure.Circle({_random.Next(-2, 5)})", $"new Figure.Box({_random.Next(4)}, {_random.Next(4)})", "new Figure.Twice(null, null)");
            case "Node?":
                return Pick("null", "new Node()", $"new Node {{ Value = {_random.Next(5)} }}", $"new Leaf {{ Extra = {_random.Next(5)} }}");
            case "int[]":
                return $"new int[] {{ {_random.Next(5)}, {_random.Next(-3, 5)}, {_random.Next(5)} }}";
            case "(int, bool)":
                return $"({Literal("int")}, {Literal("bool")})";
        }

        if (s_nullables.Contains(type))
            return Chance(35) ? "null" : Literal(type[..^1]);

        if (s_tuples.Contains(type))
            return $"({string.Join(", ", GetParts(type).Select(Literal))})";

        var number = Pick("0", "1", "2", "3", "7", "100", "127", "128", "255", "256", "1000", "32767", "65535", "2147483647", "-1", "-2", "-128", "-2147483648", "4294967295", "9223372036854775807");
        var value = decimal.Parse(number, CultureInfo.InvariantCulture);
        var (low, high) = type switch
        {
            "byte" => (0m, 255m),
            "sbyte" => (-128, 127),
            "short" => (-32768, 32767),
            "ushort" => (0, 65535),
            "int" => (int.MinValue, int.MaxValue),
            "uint" => (0, uint.MaxValue),
            "ulong" => (0, ulong.MaxValue),
            _ => (long.MinValue, long.MaxValue),
        };
        return low <= value && value <= high && Chance(35) ? number : _random.Next(10).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A literal that keeps its type where the context gives none, and that is rarely a constant for the compiler.</summary>
    private string Typed(string type)
        => type == "Node?" && _isCondition ? "((Node?)null)"
            : type is "bool" || IsNumber(type) && Chance(90) ? $"(({type}?){Literal(type)}).Value"
            : type == "(int, bool)" ? Literal(type)
            : type == "int[]" && _isCondition ? "((int[])null!)"
            : type is "bool" or "double" or "float" or "decimal" or "int[]" or "Color" ? Literal(type)
            : $"(({type})({Literal(type)}))";

    private string Expression(string type, int depth)
    {
        if (depth <= 0 || Chance(15))
            return TryVariable(t => t == type, out var variable) && Chance(75) ? variable.Name : Typed(type);

        int next = depth - 1;
        switch (_random.Next(12))
        {
            case 0:
                var (condition, consequence, alternative) = (Expression("bool", next), Expression(type, next), Expression(type, next));
                // A debug build of Roslyn fails on "true ? (int?)null : (int?)null", a constant of a nullable type.
                if (s_nullables.Contains(type) && consequence == alternative)
                    alternative = $"(({type}){Literal(type[..^1])})";
                return $"({condition} ? {consequence} : {alternative})";

            case 1:
                var source = Pick("int", "Figure?", "int?", "string?", "Color", "byte", "double");
                return $"({Expression(source, next)} switch {{ {Pattern(source, 2)} when {Expression("bool", next)} => {Expression(type, next)}, {Pattern(source, 0)} => {Expression(type, next)}, _ => {Expression(type, next)} }})";

            case 2 when type.EndsWith('?'):
                return $"({Expression(type, next)} ?? {Expression(type, next)})";

            case 3 when type is "long" or "double" or "decimal" && Chance(40):
                return $"({Expression("int?", next)} ?? {Expression(type, next)})";

            case 3 when s_nullables.Contains(type + "?"):
                var nullable = Expression(type + "?", next);
                return Pick($"({nullable} ?? {Expression(type, next)})", $"{nullable}.GetValueOrDefault()", Chance(30) ? $"{nullable}.Value" : $"{nullable}.GetValueOrDefault({Expression(type, next)})");

            case 4 when s_tuples.Where(t => GetParts(t).Contains(type)).ToArray() is { Length: > 0 } tuples:
                var tuple = Pick(tuples);
                return $"{Expression(tuple, next)}.Item{Array.IndexOf(GetParts(tuple), type) + 1}";

            case 5 when !_isCondition && TryVariable(t => t == type, out var target):
                return $"({target.Name} = {Expression(type, next)})";
        }

        if (type != "char" && (s_integers.Contains(type) || IsReal(type)) && Chance(12))
            return MathCall(type, next);

        return type switch
        {
            "bool" => Condition(next),
            _ when s_integers.Contains(type) => Integer(type, next),
            _ when IsReal(type) => Real(type, next),
            "string?" => Pick(Typed(type), Expression("(int?, string?)", next) + ".Item2"),
            "Color" => Pick(Typed(type), $"((Color){Expression("byte", next)})"),
            // The static type would make some patterns impossible.
            "Figure?" => "((Figure?)" + Pick(
                $"new Figure.Circle({Expression("int", next)})", $"new Figure.Box({Expression("int", next)}, {Expression("long", next)})",
                $"new Figure.Twice({Expression(type, next)}, {Expression("int?", next)})", $"({Expression(type, next)} as Figure.Circle)",
                $"(new Figure.Box({Expression("int", next)}, 3) with {{ Width = {Expression("int", next)} }})") + ")",
            "Node?" => $"((Node?){Pick(Typed(type), $"{Expression(type, next)}?.Next", $"({Expression(type, next)} as Leaf)")})",
            _ when s_nullables.Contains(type) => Nullable(type, next),
            _ when s_tuples.Contains(type) => Tuple(type, next),
            _ => Typed(type),
        };
    }

    /// <summary>A call whose contract comes from the prelude.</summary>
    private string MathCall(string type, int depth)
    {
        string Argument() => Expression(type, depth);
        var clamp = type is "double" or "float" ? $"Math.Max({Argument()}, {Argument()})" : $"Math.Clamp({Argument()}, {Typed(type)}, {Typed(type)})";
        var any = Pick($"Math.Max({Argument()}, {Argument()})", $"Math.Min({Argument()}, {Argument()})", clamp);
        if (type is "int" && Chance(25))
            return $"Math.Sign({Expression(Pick("int", "sbyte", "decimal", "double", "float"), depth)})";

        if (!type.StartsWith('u') && type != "byte" && Chance(30))
            return $"Math.Abs({Argument()})";

        if (type == "decimal" && Chance(60))
            return Pick($"Math.Round({Argument()}, {_random.Next(4)})", $"Math.Round({Argument()}, MidpointRounding.AwayFromZero)", $"Math.{Pick("Floor", "Ceiling", "Truncate", "Round")}({Argument()})");

        return type is "double" or "float" && Chance(60) ? $"{(type == "float" ? "MathF" : "Math")}.{Pick("Floor", "Ceiling", "Truncate", "Round", "Sqrt")}({Argument()})" : any;
    }

    private string Tuple(string type, int depth)
        => Chance(25) && type is "(int, int)" or "(byte, long)"
            ? Cast(type, Expression(type == "(int, int)" ? "(byte, long)" : "(int, int)", depth))
            : $"({string.Join(", ", GetParts(type).Select(p => p == "(int, bool)" ? $"({Expression("int", depth)}, {Expression("bool", depth)})" : Expression(p, depth)))})";

    private string Cast(string type, string operand) => !_isCondition && Chance(60) ? $"unchecked(({type}){operand})" : $"(({type}){operand})";

    private string Integer(string type, int depth)
    {
        switch (_random.Next(9))
        {
            case 0:
                return Cast(type, Expression(Pick([.. s_integers, "Color", "double", "float", "decimal", "int?", "byte?"]), depth));
            case 1 when type is "int":
                return Pick($"({Expression("string?", depth)} ?? \"a\").Length", $"{Expression("int[]", 0)}.Length", $"{Expression("int[]", 0)}[{(Chance(20) ? Expression("byte", 1) : _random.Next(3))}]");
            case 2 when type is "int" && !_isCondition:
                return Pick($"({Expression("Node?", depth)} ?? {Expression("Node?", depth)} ?? new Leaf()).Value", $"((Figure.Circle){Expression("Figure?", depth)}!).Radius");
            case 3 when type is "byte" && !_isCondition:
                return $"({Expression("Node?", depth)} ?? new Node()).Small";
            case 4 when type is "int" or "long" or "short" or "sbyte":
                return Cast(type, $"(-{Expression(type, depth)})");
        }

        return Cast(type, Chance(70)
            ? $"({Expression(type, depth)} {Pick("+", "-", "*", "+", "-")} {Expression(type, depth)})"
            : $"({Expression(type, depth)} {Pick("/", "%")} {(Chance(15) ? Expression(type, depth) : $"(({type}?){_random.Next(1, 8)}).Value")})");
    }

    private string Real(string type, int depth)
    {
        if (type == "decimal" && _isCondition)
            return Typed(type);

        if (Chance(30))
            return Cast(type, Expression(Pick([.. s_integers, .. type == "decimal" ? ["decimal"] : new[] { "double", "float", "float" }]), depth));

        return type == "double" && !_isCondition && Chance(15) ? $"({Expression("Node?", depth)} ?? new Node {{ Weight = 0.5 }}).Weight"
            : Chance(10) ? $"(-{Expression(type, depth)})"
            : $"({Expression(type, depth)} {(type == "decimal" ? Pick("+", "-", "*", "/", "%") : Pick("+", "-", "*", "/"))} {Expression(type, depth)})";
    }

    private string Nullable(string type, int depth)
    {
        if (Chance(20))
            return $"(({type}){Expression(type[..^1], depth)})";

        if (type == "bool?")
            return $"({Expression(type, depth)} {Pick("&", "|")} {Expression(type, depth)})";

        if (type == "Color?" || type == "decimal?" && _isCondition)
            return Typed(type);

        if (type == "int?" && Chance(30))
            return Pick($"({Expression("Node?", depth)}?.Value)", $"({Expression("string?", depth)}?.Length)", $"((int?){Expression(Pick("long?", "byte?", "double?"), depth)})");

        var operation = $"({Expression(type, depth)} {Pick("+", "-", "*")} {Expression(type, depth)})";
        return type == "byte?" ? Cast(type, operation) : operation;
    }

    private string Condition(int depth)
    {
        string type;
        switch (_random.Next(10))
        {
            case 0:
                return $"({Expression("bool", depth)} {Pick("&&", "||", "&", "|", "^", "==", "!=")} {Expression("bool", depth)})";

            case 1:
                return $"!({Expression("bool", depth)})";

            case 2 or 3 or 4:
                type = Pick("int", "Figure?", "Figure?", "int?", "string?", "Color", "double", "byte", "Node?", "(int, int)", "float", "char", "bool?", "(int?, string?)");
                return $"({Expression(type, depth)} is {Pattern(type, 2)})";

            case 5:
                // The variable of a pattern.
                var name = NewName("m");
                (type, var pattern, var use) = Pick(
                    ("Figure?", $"Figure.Circle {name}", $"{name}.Radius"), ("Figure?", $"Figure.Box {{ Width: var {name} }}", name), ("Figure?", $"Figure.Twice(_, {{ }} {name})", name),
                    ("int?", $"{{ }} {name}", name), ("Node?", $"Leaf {name}", $"{name}.Extra"), ("string?", $"{{ Length: > 0 and var {name} }}", name));
                return $"({Expression(type, depth)} is {pattern} && {use} {Pick("<", ">", "==", "!=", "<=")} {Expression("int", depth)})";

            case 6:
                type = Pick(s_nullables);
                return $"({Expression(type, depth)} {(type is "bool?" or "Color?" ? Pick("==", "!=") : Pick("==", "!=", "<", "<=", ">", ">="))} {Expression(type, depth)})";

            case 7:
                type = Pick("string?", "Figure?", "Node?", "Color", "(int, int)");
                return type[0] == '('
                    ? Chance(60) ? $"({Expression(Pick("(int, int)", "(byte, long)"), depth)} {Pick("==", "!=")} {Expression(Pick("(int, int)", "(byte, long)"), depth)})"
                    : $"(({Expression("int", 0)}, {Expression("int?", 0)}) {Pick("==", "!=")} ({Expression("int", 0)}, {Expression("int?", 0)}))"
                    : $"({Expression(type, depth)} {Pick("==", "!=")} {Expression(type, depth)})";

            default:
                type = Pick([.. s_integers, "double", "double", "float", "decimal"]);
                return $"({Expression(type, depth)} {Pick("==", "!=", "<", "<=", ">", ">=")} {Expression(type, depth)})";
        }
    }

    private string Pattern(string type, int depth)
    {
        if (depth > 0)
        {
            switch (_random.Next(8))
            {
                case 0 or 1:
                    return $"not {(Chance(50) ? $"({Pattern(type, depth - 1)})" : Pattern(type, 0))}";
                case 2:
                    return $"({Pattern(type, depth - 1)} or {Pattern(type, depth - 1)})";
                case 3:
                    return $"(not {Pattern(type, 0)} and not {Pattern(type, 0)})";
            }
        }

        return type switch
        {
            "Figure?" => Pick(
                "null", "Figure.Dot", "Figure.Circle", "Figure.Box", "{ }", $"Figure.Circle({Pattern("int", 0)})", $"Figure.Box {{ Width: {Pattern("int", 0)} }}",
                $"Figure.Twice {{ Tag: {Pattern("int?", 0)} }}", "Figure.Twice(null, _)", "Figure.Twice(Figure.Circle, _)"),
            "Node?" => Pick("null", "{ }", "Leaf", $"{{ Value: {Pattern("int", 0)} }}", "{ Next: null }", "Leaf { Extra: 0 }"),
            "string?" => Pick("null", "\"\"", "\"a\"", "{ }", "{ Length: 1 }", "{ Length: > 1 }"),
            "bool?" => Pick("null", "true", "false"),
            "int?" => Pick("null", "{ }", $"{Pick("<", ">", "<=", ">=")} {_random.Next(4)}", _random.Next(4).ToString(CultureInfo.InvariantCulture)),
            "(int, int)" => $"({Pattern("int", 0)}, {Pick("_", Pattern("int", 0))})",
            "(int?, string?)" => $"({Pattern("int?", 0)}, {Pick("_", Pattern("string?", 0))})",
            "Color" => Literal(type),
            "double" or "float" => Chance(50) ? $"{Pick("<", ">", "<=", ">=")} {Pick("0", "1.5f", "100")}" : type == "float" ? Literal(type) : Pick("0.0", "1.0", "0.1", "3.0", "double.NaN"),
            _ => Chance(40) ? $"{Pick("<", ">", "<=", ">=")} {Literal(type)}" : Literal(type),
        };
    }

    #endregion
}
