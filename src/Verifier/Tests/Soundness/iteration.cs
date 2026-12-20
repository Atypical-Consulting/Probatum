// 'foreach', strings, and the proofs about sequences.
#nullable enable

public static class Iterations
{
    public static int Last(int[] a)
        requires a.Length > 0
        ensures result == a[a.Length - 1]
    {
        int r = 0;
        foreach (var x in a)
            ghost index i
            invariant i > 0 ==> r == a[i - 1]
        {
            r = x;
        }
        return r;
    }

    public static void IndexInTheBody(int[] a)
    {
        foreach (var x in a)
            ghost index i
        {
            ghost int j = i;
            assert x == a[j];
            assert j > 0;                                 //! AssertionMightNotHold
        }
    }

    public static int First(int[] a)
        requires a.Length > 0
        ensures result == a[0]                            //! PostconditionMightNotHold
    {
        int r = 0;
        foreach (var x in a)
            ghost index i
            invariant i > 0 ==> r == a[i - 1]
        {
            r = x;
        }
        return r;
    }

    public static void Modified(int[] a)
        modifies a
    {
        foreach (var x in a)
        {
            a[0] = 1;                                     //! CollectionModifiedDuringIteration
        }
    }

    public static void BreakEarly(int[] a)
    {
        int n = 0;
        foreach (var x in a)
            ghost index i
            invariant n == i
        {
            if (x == 0) break;
            n++;
        }
        assert n == a.Length;                             //! AssertionMightNotHold
    }

    public static void Characters(string s)
        requires s.Length > 0
    {
        char c = s[0];
        char d = s[1];                                    //! IndexOutOfRange
    }

    public static void Strings()
    {
        assert "ab".Length == 2;
        assert "ab" != "ba";
        assert "ab" == "ba";                              //! AssertionMightNotHold
    }

    public static void Do(int n)
        requires n >= 0
    {
        int i = 0;
        do                                                //! NotSupportedInVerifiedCode
        {
            i = 5;
        }
        while (i < 3);
    }

    public static void Forever()
    {
        while (true)                                      //! TerminationMightFail
        {
        }
    }

    public static void Slices(int[] a)
        requires a.Length == 3
    {
        assert a[0..2].Length == 2;
        assert a[..] == a[0..3];
        assert a[1..] == [a[1], a[2]];
        assert a[1..] == [a[0], a[1]];                    //! AssertionMightNotHold
        assert a[2..5].Length == 3;                       //! IndexOutOfRange
    }

    public static void OldInLoop(int[] a)
        requires a.Length > 0
        modifies a
        ensures a[0] == old(a[0]) + 1                     //! PostconditionMightNotHold
    {
        for (int i = 0; i < 1; i++)
            invariant 0 <= i && i <= 1
        {
            if (a[0] < 5) a[0]++;
        }
    }
}
