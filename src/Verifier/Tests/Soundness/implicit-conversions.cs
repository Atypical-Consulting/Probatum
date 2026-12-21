// The comparisons of tuples, and the conversions that a statement or an operator applies by itself.
#nullable enable

public class Money
{
    public int Amount;

    [NotVerified]
    public static bool operator ==(Money a, Money b) => true;

    [NotVerified]
    public static bool operator !=(Money a, Money b) => false;
}

public static class ImplicitConversions
{
    // The operator of the class decides, not the reference.
    public static void OperatorOfAComponent(Money a, Money b)
        requires !ReferenceEquals(a, b)
    {
        bool same = (a, 1) == (b, 1);                     //! NotSupportedInVerifiedCode
        assert !same;
    }

    public static void Tuples((int, long) a, (long, int) b)
    {
        bool same = a == b;
        assert same == (a.Item1 == b.Item1 && a.Item2 == b.Item2);
        assert (a != b) == !same;
        assert !same;                                     //! AssertionMightNotHold
    }

    public static void Nested((int, (int, int)) a, (int, (int, int)) b)
    {
        bool same = a == b;
        assert same ==> a.Item2.Item2 == b.Item2.Item2;
        assert same;                                      //! AssertionMightNotHold
    }

    public static void NaN((double, int) a)
    {
        bool same = a == a;
        assert same;                                      //! AssertionMightNotHold
    }

    public static void Nullables((int?, string?) a)
        requires a == (null, "a")
    {
        assert a.Item1 == null && a.Item2 == "a";
        assert a.Item1 == 0;                              //! AssertionMightNotHold
    }

    public static void Coalescing(int? a)
    {
        decimal d = a ?? 1.5m;
        assert a == 3 ==> d == 3;
        assert a == null ==> d == 1.5m;
        assert d == 1.5m;                                 //! AssertionMightNotHold
    }

    // A float has 24 bits.
    public static void RoundedCoalescing(int? a)
        requires a == 16777217
    {
        float f = a ?? 0.5f;
        assert f == 16777217.0;                           //! AssertionMightNotHold
    }

    public static void Elements(int[] a)
        requires a.Length > 0
        requires forall i in 0..a.Length => a[i] == 3
    {
        foreach (decimal x in a)
        {
            assert x == 3;
            assert x == 4;                                //! AssertionMightNotHold
        }
    }

    public static void NarrowElements(int[] a)
    {
        foreach (byte x in a)                             //! OverflowPossible
            assert x <= 255;
    }

    public static void Deconstruction((int, int) t)
        requires t.Item1 == 4
    {
        double x;
        decimal? y;
        (x, y) = t;
        assert x == 4 && y == t.Item2;
        assert y == 4;                                    //! AssertionMightNotHold
    }
}
