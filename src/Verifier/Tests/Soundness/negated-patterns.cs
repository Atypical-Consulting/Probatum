// The pattern 'not' is a negation, and only one.
#nullable enable

public closed record Figure
{
    public sealed record Circle(int Radius) : Figure;
    public sealed record Square(int Side) : Figure;
}

public static class NegatedPatterns
{
    public static void Numbers(int n)
        requires n == 3
    {
        assert n is not 4;
        assert n is not (1 or 2);
        assert n is not not 3;
        assert !(n is not 3);
        assert n is not 3;                                //! AssertionMightNotHold
    }

    public static void Text(string? s)
    {
        if (s is not null)
        {
            assert s != null;
            assert s.Length >= 0;
        }

        assert s is not null;                             //! AssertionMightNotHold
    }

    public static int TextLength(string? s)
    {
        if (s is not null)
            return 0;

        return s.Length;                                  //! NullDereference
    }

    public static void Optional(int? n)
        requires n == 3
    {
        assert n is not null;
        assert n is null;                                 //! AssertionMightNotHold
    }

    public static void Cases(Figure shape)
        requires (shape is Figure.Circle)
    {
        assert shape is not null && shape is not Figure.Square;
        assert shape is not Figure.Circle;                 //! AssertionMightNotHold
    }

    // The variable has a value when the test fails.
    public static int Side(Figure shape)
        requires shape != null
        ensures (shape is Figure.Circle) || result == ((Figure.Square)shape).Side
    {
        if (shape is not Figure.Square square)
            return 0;

        return square.Side;
    }

    public static int SideTooSmall(Figure.Square shape)
        ensures result > 0                                //! PostconditionMightNotHold
    {
        if (shape is not { Side: > 0 })
            return shape.Side;

        return 1;
    }
}
