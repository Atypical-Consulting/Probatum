// The parameters passed by reference, the tuples and the generic code.
#nullable enable

public static class Parameters
{
    public static void Set(out int x)
        ensures x == 3
    {
        x = 3;
    }

    public static void Add(ref int x)
        requires x < 100
        ensures x == old(x) + 1
    {
        x++;
    }

    public static void AddBad(ref int x)
        requires x < 100
        ensures x == old(x)                               //! PostconditionMightNotHold
    {
        x++;
    }

    public static void Use()
    {
        int a;
        Set(out a);
        assert a == 3;
        Add(ref a);
        assert a == 4;
        assert a == 3;                                    //! AssertionMightNotHold
    }

    public static void UseArray(int[] a)
        requires a.Length > 1 && a[0] == 1 && a[1] == 1
        modifies a
    {
        Add(ref a[0]);                                    //! NotSupportedInVerifiedCode
    }

    public static void UseTwice()
    {
        int a = 1;
        AddBoth(ref a, ref a);                            //! NotSupportedInVerifiedCode
    }

    public static void AddBoth(ref int x, ref int y)
        requires x < 100 && y < 100
        ensures x == old(x) + 1 && y == old(y) + 1
    {
        x++;
        y++;
    }

    public static (int, int) Pair(int x)
        ensures result.Item1 == x && result.Item2 == 1
        => (x, 1);

    public static void Deconstruct()
    {
        var (a, b) = Pair(5);
        assert a == 5 && b == 1;
        (a, b) = (b, a);
        assert a == 1 && b == 5;
        assert a == 5;                                    //! AssertionMightNotHold
    }

    public static pure T Identity<T>(T x)
        ensures result == x
        => x;

    public static void Generic()
    {
        assert Identity(3) == 3;
        assert Identity("a") == "b";                      //! AssertionMightNotHold
    }

    public static int NullableValue(int? x)
    {
        return x.Value;                                   //! NullDereference
    }

    public static int NullableCoalesce(int? x)
        ensures x == null ==> result == 7
        ensures x != null ==> result == x.Value
        => x ?? 7;

    public static int Conditional(string? s)
        ensures s == null ==> result == -1
        ensures s != null ==> result == s.Length
        => s?.Length ?? -1;

    public static void ParameterAssigned(int x)
        ensures result_is(x, 1)                           //! PostconditionMightNotHold
    {
        x = 1;
    }

    public static pure bool result_is(int x, int y) => x == y;
}
