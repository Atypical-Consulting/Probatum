// The datatypes, the ghost collections and the comprehensions.
#nullable enable

public closed record Shape
{
    public sealed record Circle(int Radius) : Shape;
    public sealed record Square(int Side) : Shape;
}


public static class Data
{
    public static pure int Size(Shape s) => s switch
    {
        Shape.Circle(var r) => r,
        Shape.Square(var a) => a,
    };

    public static void Sizes()
    {
        assert Size(new Shape.Circle(3)) == 3;
        assert new Shape.Circle(3) != new Shape.Square(3);
        assert new Shape.Circle(3) == new Shape.Circle(3);
        assert Size(new Shape.Square(3)) == 4;                  //! AssertionMightNotHold
    }

    public static void Sequences(int[] a)
        requires a.Length > 2
    {
        ghost seq<int> s = [1, 2, 3];
        assert s.Length == 3;
        assert s[1] == 2;
        assert s + [4] == [1, 2, 3, 4];
        assert s == [1, 3, 2];                            //! AssertionMightNotHold
    }

    public static void SequenceBounds()
    {
        ghost seq<int> s = [1, 2, 3];
        assert s[3] == 0;                                 //! IndexOutOfRange
    }

    public static void Sets()
    {
        ghost set<int> s = [1, 2, 2];
        assert 1 in s;
        assert !(3 in s);
        assert s == [2, 1];
        assert s.Count == 3;                              //! AssertionMightNotHold
    }

    public static void Multisets()
    {
        ghost multiset<int> s = [1, 2, 2];
        assert s.Count == 3;
        assert s == [2, 1, 2];
        assert s == [1, 2];                               //! AssertionMightNotHold
    }

    public static int Total(int[] a)
        requires forall i in 0..a.Length => 0 <= a[i] && a[i] <= 10
        requires a.Length <= 1000
        ensures result == sum i in 0..a.Length => a[i]
    {
        int t = 0;
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i && i <= a.Length
            invariant t == sum k in 0..i => a[k]
            invariant 0 <= t && t <= 10 * i
        {
            t += a[i];
        }
        return t;
    }

    public static int TotalBad(int[] a)
        requires a.Length == 2 && a[0] == 1 && a[1] == 2
        ensures result == sum i in 0..a.Length => a[i]   //! PostconditionMightNotHold
        => 1;

    public static int Best(int[] a)
        requires a.Length > 0
        ensures result == max i in 0..a.Length => a[i]   //! PostconditionMightNotHold
        => a[0];

    public static void EmptyMaximum(int[] a)
    {
        assert (max i in 0..a.Length => a[i]) >= int.MinValue;   //! EmptyRangeInMinMax
    }
}
