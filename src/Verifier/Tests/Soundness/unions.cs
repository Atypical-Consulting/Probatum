// The unions of C# 15: the empty value, overlapping cases, the content of a case.
#nullable enable

public sealed record Off(int Reason);
public sealed record On(int Level);
public union Power(Off, On);

public union Number(int, string);

public static class Unions
{
    public static void WrongCase()
    {
        Power p = new Off(1);
        assert p is Off;
        assert p is On;                                         //! AssertionMightNotHold
    }

    public static void Content()
    {
        Power p = new On(2);
        if (p is On x)
            assert x.Level == 3;                                //! AssertionMightNotHold
    }

    public static void Values()
    {
        Number n = 3;
        if (n is int i)
            assert i == 3;
        else
            assert false;
        assert n is 3;
        assert n is not string;
        assert n is string;                                     //! AssertionMightNotHold
    }

    public static void Parameter(Power p)
    {
        assert p is Off || p is On;
        assert p is not null;
        assert p is null;                                       //! AssertionMightNotHold
    }

    public static int Guarded(Power p)
        => p switch                                             //! MatchNotExhaustive
        {
            On x when x.Level > 0 => 1,
            Off => 2,
        };

    public static void Empty(On? on)
    {
        Power p = on;                                           //! NullForgivingUnproven
        assert p is On;
    }

    public static void Arrays()
    {
        Power[] a = new Power[1];                               //! NonNullArrayNotInitialized
        assert a[0] is Off || a[0] is On;
    }

    public static void Tuple()
    {
        (Power, int) t = default;                               //! NotSupportedInVerifiedCode
    }

    public static bool Maybe(Power? p) => p is On;              //! NotSupportedInVerifiedCode
}

// A pattern on a union tests the content, never the union object itself.
[System.Runtime.CompilerServices.Union]
public sealed class Boxed
{
    public Boxed(string s) { }

    public object? Value => null;
}

public static class CustomUnions
{
    public static void Hole(Boxed b)
    {
        assert !(b is string);                                  //! NotSupportedInVerifiedCode
    }

    public static Boxed Make() => "a";                          //! NotSupportedInVerifiedCode
}

// Overlapping cases: a value built from Horse is also matched by Mammal.
public class Mammal;
public sealed class Horse : Mammal;
public union Herd(Mammal, Horse);

public static class Overlap
{
    public static void Hole(Horse d)                              //! NotSupportedInVerifiedCode
    {
        Herd p = d;
        assert !(p is Mammal);
    }
}

// A constructor written in the body of a union is not trusted: it is verified, and the union is refused where it is used.
public union Odd(Off, On)
{
    public Odd(int reason, int level) : this(new Off(reason)) { }     //! NotSupportedInVerifiedCode
}

public static class Bodies
{
    public static bool Hole(Odd o) => o is On;                  //! NotSupportedInVerifiedCode
}
