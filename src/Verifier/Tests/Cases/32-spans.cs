// 32 — Span<T> et ReadOnlySpan<T>
// Un span est une fenêtre sur un tableau. Dans une clause modifies ou reads, il ne désigne que ses éléments.
#nullable enable
using System;

public static class Spans
{
    public static int Sum(ReadOnlySpan<int> values)
        requires forall i in 0..values.Length => 0 <= values[i] && values[i] <= 10
        requires values.Length <= 1000
        ensures 0 <= result && result <= 10 * values.Length
    {
        int sum = 0;
        for (int i = 0; i < values.Length; i++)
            invariant 0 <= i && i <= values.Length
            invariant 0 <= sum && sum <= 10 * i
        {
            sum += values[i];
        }

        return sum;
    }

    // OK : foreach
    public static bool Contains(ReadOnlySpan<int> values, int wanted)
        ensures result == exists i in 0..values.Length => values[i] == wanted
    {
        foreach (int value in values)
            ghost index i
            invariant forall j in 0..i => values[j] != wanted
        {
            if (value == wanted)
                return true;
        }

        return false;
    }

    public static void Fill(Span<int> target, int value)
        modifies target
        ensures forall i in 0..target.Length => target[i] == value
    {
        for (int i = 0; i < target.Length; i++)
            invariant 0 <= i && i <= target.Length
            invariant forall j in 0..i => target[j] == value
        {
            target[i] = value;
        }
    }

    // OK : les deux moitiés sont disjointes, la seconde écriture ne change pas la première
    public static void Halves(int[] a)
        requires a.Length == 10
        modifies a
        ensures forall i in 0..5 => a[i] == 1
        ensures forall i in 5..10 => a[i] == 2
    {
        Fill(a.AsSpan(0, 5), 1);
        Fill(a.AsSpan(5), 2);
    }

    // OK : récursion sur une tranche
    public static void Clear(Span<int> s)
        modifies s
        ensures forall i in 0..s.Length => s[i] == 0
        decreases s.Length
    {
        if (s.IsEmpty)
            return;

        s[0] = 0;
        Clear(s[1..]);
    }

    public static void Swap(Span<int> s, int i, int j)
        requires 0 <= i && i < s.Length && 0 <= j && j < s.Length
        modifies s
        ensures s[i] == old(s[j]) && s[j] == old(s[i])
        ensures forall k in 0..s.Length => k == i || k == j || s[k] == old(s[k])
    {
        (s[i], s[j]) = (s[j], s[i]);
    }

    // OK : les mêmes éléments, dans l'ordre
    public static void Sort(Span<int> s)
        modifies s
        ensures forall i in 0..s.Length => forall j in i..s.Length => s[i] <= s[j]
        ensures multiset(s[..]) == old(multiset(s[..]))
    {
        for (int i = 0; i < s.Length; i++)
            invariant 0 <= i && i <= s.Length
            invariant forall p in 0..i => forall q in p..s.Length => s[p] <= s[q]
            invariant multiset(s[..]) == old(multiset(s[..]))
        {
            int least = i;
            for (int j = i + 1; j < s.Length; j++)
                invariant i <= least && least < s.Length && i < j && j <= s.Length
                invariant forall q in i..j => s[least] <= s[q]
            {
                if (s[j] < s[least])
                    least = j;
            }

            (s[i], s[least]) = (s[least], s[i]);
        }
    }

    // OK : une fonction pure lit le span
    public static pure int Count(ReadOnlySpan<int> s, int wanted)
        reads s
        ensures 0 <= result && result <= s.Length
        decreases s.Length
        => s.IsEmpty ? 0 : Count(s.Slice(1), wanted) + (s[0] == wanted ? 1 : 0);

    // OK : les membres du prélude
    public static int[] Copy(int[] source)
        ensures fresh(result)
        ensures result[..] == source[..]
    {
        var target = new int[source.Length];
        source.AsSpan().CopyTo(target);
        return target;
    }

    public static int Local()
        ensures result == 7
    {
        Span<int> buffer = stackalloc int[4];
        buffer.Clear();
        buffer[^1] = 7;
        return buffer[0] + buffer[3];
    }

    // OK : un tableau null donne un span vide
    public static void OfNull(int[]? a)
        requires a == null
    {
        Span<int> s = a;
        assert s.Length == 0;
        assert s.IsEmpty;
    }

    // ÉCHEC : l'indice est relatif au span
    public static void OutOfRange(int[] a)
        requires a.Length == 10
        modifies a
    {
        var s = a.AsSpan(5);
        s[5] = 0;                                         //! IndexOutOfRange
    }

    // ÉCHEC : la tranche dépasse
    public static void BadSlice(Span<int> s)
    {
        var t = s.Slice(1);                               //! IndexOutOfRange
    }

    // ÉCHEC : modifies manquant
    public static void NoModifies(Span<int> s)
        requires s.Length > 0
    {
        s[0] = 1;                                         //! ModifiesViolation
    }

    // ÉCHEC : l'élément est dans le tableau, pas dans la partie déclarée
    public static void OutsideOfThePart(Span<int> s)
        requires s.Length == 10
        modifies s.ToArray()                              //! ImpureCallInContract
    {
    }

    public static void Outside(Span<int> s)
        requires s.Length == 10
        modifies s.Slice(0, 5)
    {
        s[4] = 1;
        s[5] = 1;                                         //! ModifiesViolation
    }

    // ÉCHEC : reads manquant
    public static pure int First(ReadOnlySpan<int> s)
        requires s.Length > 0
        => s[0];                                          //! ReadsViolation

    // ÉCHEC : le contenu de stackalloc n'est pas défini
    public static void Undefined()
    {
        Span<int> s = stackalloc int[4];
        assert s[0] == 0;                                 //! AssertionMightNotHold
    }

    // Hors périmètre : le texte d'une chaîne, les références aux éléments
    public static int OfString(string s)
    {
        ReadOnlySpan<char> text = s;                      //! NotSupportedInVerifiedCode
        return text.Length;
    }

    public static void ByReference(Span<int> s)
        modifies s
    {
        foreach (ref int item in s)                       //! NotSupportedInVerifiedCode
            item = 0;
    }
}
