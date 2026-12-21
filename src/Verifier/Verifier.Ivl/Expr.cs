// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Verifier.Ivl;

/// <summary>
/// A sort of the logic, like <c>Int</c> or <c>Seq&lt;Int&gt;</c>. Two sorts with the same text are the same sort.
/// </summary>
public sealed record Sort
{
    public static readonly Sort Bool = new("Bool");
    public static readonly Sort Int = new("Int");
    public static readonly Sort Real = new("Real");

    public Sort(string name, params ImmutableArray<Sort> arguments)
    {
        Name = name;
        Arguments = arguments;
        _text = arguments.IsEmpty ? name : $"{name}<{string.Join(",", arguments)}>";
    }

    private readonly string _text;

    public string Name { get; }
    public ImmutableArray<Sort> Arguments { get; }

    public bool Equals(Sort? other) => other?._text == _text;
    public override int GetHashCode() => _text.GetHashCode();
    public override string ToString() => _text;
}

/// <summary>
/// An expression of the intermediate language. The logic is total: every expression has a value, and the translator
/// emits the checks that C# needs as assertions. Equality is structural.
/// </summary>
public abstract class Expr(Sort sort, int hash) : IEquatable<Expr>
{
    public static readonly Expr True = new Literal("true", Sort.Bool);
    public static readonly Expr False = new Literal("false", Sort.Bool);

    private readonly int _hash = hash;

    public Sort Sort { get; } = sort;

    public abstract ImmutableArray<Expr> Children { get; }
    protected abstract bool EqualsCore(Expr other);

    public bool Equals(Expr? other) => ReferenceEquals(this, other) || other is not null && other._hash == _hash && other.GetType() == GetType() && EqualsCore(other);
    public sealed override bool Equals(object? obj) => Equals(obj as Expr);
    public sealed override int GetHashCode() => _hash;
    public sealed override string ToString() => IvlPrinter.Print(this);

    public static Expr Bool(bool value) => value ? True : False;
    public static Expr Int(BigInteger value) => new Literal(value.ToString(CultureInfo.InvariantCulture), Sort.Int);

    /// <summary>The text is canonical, because two literals with different texts are different values: 1.50 is 1.5, and 2 is 2.0.</summary>
    public static Expr Real(decimal value)
    {
        var text = value == 0 ? "0.0" : value.ToString(CultureInfo.InvariantCulture);
        if (text.IndexOf('.') < 0)
            text += ".0";

        return Real(text);
    }

    /// <summary>The exact value of a finite number, which has a finite number of digits: 0.1 is 0.1000000000000000055511151231257827...</summary>
    public static Expr Real(double value)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        int exponent = (int)((bits >> 52) & 0x7FF);
        var number = new BigInteger((bits & 0xFFFFFFFFFFFFF) | (exponent == 0 ? 0 : 1L << 52));
        if (number.IsZero)
            return Real("0.0");

        // The value is number * 2^scale, and 2^-n is 5^n / 10^n.
        int scale = Math.Max(exponent, 1) - 1075;
        string text;
        if (scale >= 0)
        {
            text = (number << scale).ToString(CultureInfo.InvariantCulture) + ".0";
        }
        else
        {
            text = (number * BigInteger.Pow(5, -scale)).ToString(CultureInfo.InvariantCulture).PadLeft(1 - scale, '0');
            text = text.Insert(text.Length + scale, ".");
        }

        return Real(bits < 0 ? "-" + text : text);
    }

    /// <param name="text">Digits with a point.</param>
    internal static Expr Real(string text)
    {
        text = text.TrimEnd('0');
        return new Literal(text[text.Length - 1] == '.' ? text + "0" : text, Sort.Real);
    }

    public static Expr Apply(string function, Sort sort, params ImmutableArray<Expr> arguments) => new Application(function, sort, arguments);

    public static Expr Not(Expr e)
        => e == True ? False : e == False ? True : e is Application { Function: "not" } inner ? inner.Arguments[0] : Apply("not", Sort.Bool, e);

    public static Expr And(params IEnumerable<Expr> operands)
    {
        var list = operands.SelectMany(e => e is Application { Function: "and" } inner ? inner.Arguments : [e]).Where(e => e != True).ToImmutableArray();
        return list.Contains(False) ? False : list.Length switch { 0 => True, 1 => list[0], _ => Apply("and", Sort.Bool, list) };
    }

    public static Expr Or(params IEnumerable<Expr> operands)
    {
        var list = operands.SelectMany(e => e is Application { Function: "or" } inner ? inner.Arguments : [e]).Where(e => e != False).ToImmutableArray();
        return list.Contains(True) ? True : list.Length switch { 0 => False, 1 => list[0], _ => Apply("or", Sort.Bool, list) };
    }

    public static Expr Implies(Expr left, Expr right)
        => left == True || right == True ? right : left == False ? True : right == False ? Not(left) : Apply("=>", Sort.Bool, left, right);

    public static Expr Equal(Expr left, Expr right)
        => left.Equals(right) ? True
            : left == True ? right
            : right == True ? left
            : left is Literal && right is Literal ? False
            : Apply("=", Sort.Bool, left, right);

    public static Expr If(Expr condition, Expr then, Expr otherwise)
        => condition == True || then.Equals(otherwise) ? then : condition == False ? otherwise : Apply("ite", then.Sort, condition, then, otherwise);

    public static Expr ForAll(ImmutableArray<Variable> variables, Expr body, params ImmutableArray<ImmutableArray<Expr>> triggers)
        => variables.IsEmpty || body is Literal ? body : new Quantifier(isForAll: true, variables, triggers, body);

    public static Expr Exists(ImmutableArray<Variable> variables, Expr body, params ImmutableArray<ImmutableArray<Expr>> triggers)
        => variables.IsEmpty || body is Literal ? body : new Quantifier(isForAll: false, variables, triggers, body);

    public static Expr operator +(Expr left, Expr right) => Apply("+", left.Sort, left, right);
    public static Expr operator -(Expr left, Expr right) => Apply("-", left.Sort, left, right);
    public static Expr operator *(Expr left, Expr right) => Apply("*", left.Sort, left, right);

    /// <summary>The division of the real numbers. The one of the integers is <c>int.div</c>.</summary>
    public static Expr operator /(Expr left, Expr right) => Apply("/", Sort.Real, left, right);

    public static Expr operator <(Expr left, Expr right) => Apply("<", Sort.Bool, left, right);
    public static Expr operator >(Expr left, Expr right) => Apply("<", Sort.Bool, right, left);
    public static Expr operator <=(Expr left, Expr right) => Apply("<=", Sort.Bool, left, right);
    public static Expr operator >=(Expr left, Expr right) => Apply("<=", Sort.Bool, right, left);

    /// <summary>Replaces free variables. The translator gives a unique name to each bound variable, so that no capture is possible.</summary>
    public Expr Substitute(Func<Variable, Expr?> substitution) => Rewrite(e => e is Variable variable ? substitution(variable) : null);

    /// <summary>Replaces the sub-expressions for which <paramref name="rewriter"/> gives a result, from the root to the leaves.</summary>
    public Expr Rewrite(Func<Expr, Expr?> rewriter)
    {
        if (rewriter(this) is { } result)
            return result;

        switch (this)
        {
            case Application application:
                var arguments = rewriteAll(application.Arguments);
                return arguments == application.Arguments ? this : Apply(application.Function, application.Sort, arguments);

            case Quantifier quantifier:
                var body = quantifier.Body.Rewrite(rewriter);
                var triggers = quantifier.Triggers;
                for (int i = 0; i < triggers.Length; i++)
                {
                    var trigger = rewriteAll(triggers[i]);
                    if (trigger != triggers[i])
                        triggers = triggers.SetItem(i, trigger);
                }

                return ReferenceEquals(body, quantifier.Body) && triggers == quantifier.Triggers ? this : new Quantifier(quantifier.IsForAll, quantifier.Variables, triggers, body);

            default:
                return this;
        }

        ImmutableArray<Expr> rewriteAll(ImmutableArray<Expr> list)
        {
            for (int i = 0; i < list.Length; i++)
            {
                var item = list[i].Rewrite(rewriter);
                if (!ReferenceEquals(item, list[i]))
                    list = list.SetItem(i, item);
            }

            return list;
        }
    }

    /// <summary>This expression and everything under it, without the triggers.</summary>
    public IEnumerable<Expr> DescendantsAndSelf()
    {
        var pending = new Stack<Expr>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;
            foreach (var child in current.Children.Reverse())
                pending.Push(child);
        }
    }

    public IEnumerable<Variable> FreeVariables()
    {
        var bound = DescendantsAndSelf().OfType<Quantifier>().SelectMany(q => q.Variables).ToImmutableHashSet();
        return DescendantsAndSelf().OfType<Variable>().Where(v => !bound.Contains(v)).Distinct();
    }

    protected static int Combine(ImmutableArray<Expr> items, int hash)
    {
        foreach (var item in items)
            hash = unchecked(hash * 31 + item._hash);

        return hash;
    }
}

/// <summary>A number or a Boolean constant.</summary>
public sealed class Literal : Expr
{
    internal Literal(string text, Sort sort) : base(sort, text.GetHashCode()) => Text = text;

    public string Text { get; }
    public override ImmutableArray<Expr> Children => [];
    protected override bool EqualsCore(Expr other) => ((Literal)other).Text == Text;
}

/// <summary>A variable of the program, or a variable bound by a quantifier.</summary>
public sealed class Variable(string name, Sort sort) : Expr(sort, name.GetHashCode())
{
    public string Name { get; } = name;
    public override ImmutableArray<Expr> Children => [];
    protected override bool EqualsCore(Expr other) => ((Variable)other).Name == Name && other.Sort == Sort;
}

/// <summary>A call to a function of the logic. The operators are functions too, with their SMT-LIB name.</summary>
public sealed class Application : Expr
{
    internal Application(string function, Sort sort, ImmutableArray<Expr> arguments)
        : base(sort, Combine(arguments, function.GetHashCode()))
    {
        Function = function;
        Arguments = arguments;
    }

    public string Function { get; }
    public ImmutableArray<Expr> Arguments { get; }
    public override ImmutableArray<Expr> Children => Arguments;
    protected override bool EqualsCore(Expr other) => ((Application)other).Function == Function && other.Sort == Sort && ((Application)other).Arguments.SequenceEqual(Arguments);
}

public sealed class Quantifier : Expr
{
    internal Quantifier(bool isForAll, ImmutableArray<Variable> variables, ImmutableArray<ImmutableArray<Expr>> triggers, Expr body)
        : base(Sort.Bool, Combine([body], isForAll ? 1 : 2))
    {
        IsForAll = isForAll;
        Variables = variables;
        Triggers = triggers;
        Body = body;
    }

    public bool IsForAll { get; }
    public ImmutableArray<Variable> Variables { get; }

    /// <summary>The alternatives, each one being a list of terms that must all be found.</summary>
    public ImmutableArray<ImmutableArray<Expr>> Triggers { get; }
    public Expr Body { get; }
    public override ImmutableArray<Expr> Children => [Body];

    protected override bool EqualsCore(Expr other)
        => other is Quantifier q && q.IsForAll == IsForAll && q.Variables.SequenceEqual(Variables) && q.Body.Equals(Body)
            && q.Triggers.Length == Triggers.Length && q.Triggers.Zip(Triggers, (a, b) => a.SequenceEqual(b)).All(equal => equal);
}
