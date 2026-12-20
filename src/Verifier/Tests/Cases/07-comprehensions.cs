// 07 — sum / count / min / max

public static class Comprehensions
{
    // OK : sum
    public static integer Sum(int[] a)
        ensures result == sum k in 0..a.Length => a[k]
    {
        integer s = 0;
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i && i <= a.Length
            invariant s == sum k in 0..i => a[k]
        {
            s += a[i];
        }
        return s;
    }

    // OK : count
    public static int CountZeros(int[] a)
        ensures result == count k in 0..a.Length => a[k] == 0
    {
        int c = 0;
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i && i <= a.Length
            invariant c == count k in 0..i => a[k] == 0
            invariant c <= i
        {
            if (a[i] == 0) c++;
        }
        return c;
    }

    // OK : min
    public static int Min(int[] a)
        requires a.Length > 0
        ensures result == min k in 0..a.Length => a[k]
    {
        int m = a[0];
        for (int i = 1; i < a.Length; i++)
            invariant 1 <= i && i <= a.Length
            invariant m == min k in 0..i => a[k]
        {
            if (a[i] < m) m = a[i];
        }
        return m;
    }

    // OK : max utilisé dans une assertion
    public static void MaxOfLiteral()
    {
        int[] a = [3, 9, 4];
        assert (max k in 0..a.Length => a[k]) == 9;
    }

    // ÉCHEC : valeur décalée
    public static integer SumBad(int[] a)
        ensures result == sum k in 0..a.Length => a[k]    //! PostconditionMightNotHold
        => Sum(a) + 1;

    // ÉCHEC : min sur une plage peut-être vide
    public static void MinEmpty(int[] a)
    {
        ghost int m = min k in 0..a.Length => a[k];       //! EmptyRangeInMinMax
    }
}
