// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;

namespace Verifier.Ivl;

/// <summary>An S-expression: an atom or a list. It is the notation of the IVL, of the prelude and of SMT-LIB.</summary>
public sealed class SExpr
{
    private SExpr(string? atom, ImmutableArray<SExpr> items)
    {
        Atom = atom;
        Items = items;
    }

    /// <summary>The text of an atom without its quotes, or null for a list.</summary>
    public string? Atom { get; }
    public ImmutableArray<SExpr> Items { get; }

    /// <summary>The atom that starts a list, or null.</summary>
    public string? Head => Items is [{ Atom: { } head }, ..] ? head : null;

    public override string ToString() => Atom ?? $"({string.Join(" ", Items)})";

    public static ImmutableArray<SExpr> Parse(string text)
    {
        var lists = new Stack<ImmutableArray<SExpr>.Builder>();
        lists.Push(ImmutableArray.CreateBuilder<SExpr>());
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == ';')
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
            }
            else if (c == '(')
            {
                lists.Push(ImmutableArray.CreateBuilder<SExpr>());
                i++;
            }
            else if (c == ')')
            {
                if (lists.Count == 1)
                    throw new FormatException($"Unexpected ')' at position {i}.");

                var items = lists.Pop().ToImmutable();
                lists.Peek().Add(new SExpr(atom: null, items));
                i++;
            }
            else if (c is '|' or '"')
            {
                int end = text.IndexOf(c, i + 1);
                if (end < 0)
                    throw new FormatException($"Unterminated atom at position {i}.");

                lists.Peek().Add(new SExpr(text.Substring(i + 1, end - i - 1), []));
                i = end + 1;
            }
            else
            {
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('(' or ')' or ';' or '|' or '"'))
                    i++;

                lists.Peek().Add(new SExpr(text.Substring(start, i - start), []));
            }
        }

        return lists.Count == 1 ? lists.Pop().ToImmutable() : throw new FormatException("A ')' is missing.");
    }
}
