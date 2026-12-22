// The conversion of a tuple is the one of its components.
#nullable enable

public class Celsius
{
    public int Degrees;
    public static explicit operator Celsius(Other other) => new Celsius();
}

public class Other { }

public sealed record Reading(int Value);
public union Rsi(Reading, int);

public static class TupleConversions
{
    public static void Narrow(int x)
    {
        (int, int) wide = (x, 1);
        (byte, byte) narrow = ((byte, byte))wide;                   //! OverflowPossible
    }

    public static void NarrowOk(int x)
        requires 0 <= x && x <= 255
    {
        (int, int) wide = (x, 1);
        (byte, byte) narrow = ((byte, byte))wide;
        assert narrow.Item1 == x && narrow.Item2 == 1;
        assert false;                                               //! AssertionMightNotHold
    }

    public static void Unchecked(int x)
    {
        (int, int) wide = (x, 1);
        var narrow = unchecked(((byte, byte))wide);
        assert narrow.Item1 <= 255 && narrow.Item2 == 1;
        assert narrow.Item1 == x;                                   //! AssertionMightNotHold
    }

    public static void Nested((int, (int, int)?) wide)
    {
        var narrow = ((int, (int, byte)?))wide;                     //! OverflowPossible
    }

    public static void Nullable((int, int)? wide)
        requires wide == null || wide.Value.Item1 == 3 && wide.Value.Item2 == 4
    {
        var narrow = ((byte, byte)?)wide;
        assert wide == null || narrow != null && narrow.Value.Item1 == 3;
        assert narrow != null;                                      //! AssertionMightNotHold
    }

    public static void Widen(int x, int y)
    {
        var pair = (x, y);
        (long, decimal) wide = pair;
        assert wide.Item1 == x && wide.Item2 == y;
        (long, int?) optional = pair;
        assert optional.Item2 == y;
        assert false;                                               //! AssertionMightNotHold
    }

    public static void Remove((int?, int) pair)
    {
        var value = ((int, int))pair;                               //! NullDereference
    }

    public static void UserDefined((Other, int) pair)
    {
        var converted = ((Celsius, int))pair;                       //! NotSupportedInVerifiedCode
    }

    public static void Names((int A, int B) pair)
    {
        (int C, int D) other = pair;
        assert other.C == pair.A && other.D == pair.B;
        assert other.C == other.D;                                  //! AssertionMightNotHold
    }

    // The facts of a tuple parameter assume its components non-null, so the call has to prove them.
    public static void TakeString((string, int) p)
    {
        assert p.Item1 != null;
    }

    public static void PassNull(string? s)
    {
        TakeString((s, 1));                                         //! PreconditionMightNotHold
    }

    public static void PassString(string s)
    {
        TakeString((s, 1));
    }

    public static void PassVariable(string? s, (string, int) p)
    {
        TakeString(p);
        (string?, int) t = (s, 1);
        TakeString(t);                                              //! PreconditionMightNotHold
    }

    public static void StoreNull(string? s)
    {
        (string, int) pair = (s, 1);                                //! NullForgivingUnproven
    }

    public static void TakeUnion((Rsi, int) p)
    {
        assert p.Item1 is Reading || p.Item1 is int;
    }

    public static void PassEmpty()
    {
        Reading? x = null;
        TakeUnion((x, 1));                                          //! PreconditionMightNotHold
    }

    public static void TakeNested((int, (string, int)) p)
    {
        assert p.Item2.Item1 != null;
    }

    public static void PassNested(string? s)
    {
        TakeNested((0, (s, 1)));                                    //! PreconditionMightNotHold
    }

    public static void TakeOptional((string, int)? p)
    {
        if (p != null)
            assert p.Value.Item1 != null;
    }

    public static void PassOptional(string? s, string t)
    {
        TakeOptional(null);
        TakeOptional((t, 1));
        TakeOptional((s, 1));                                       //! PreconditionMightNotHold
    }

    public static (string, int) ReturnNull(string? s)
    {
        return (s, 1);                                              //! NullForgivingUnproven
    }

    public static (string, int) ReturnString(string s)
    {
        return (s, 1);
    }

    public static void StoreElement(string? s)
    {
        var a = new (string, int)[] { (s, 1) };                     //! NullForgivingUnproven
    }

    // The elements of a new array are default tuples, whose string is null.
    public static string NewArray(int n)
        requires n > 0
    {
        var a = new (string, int)[n];                               //! NonNullArrayNotInitialized
        return a[0].Item1;
    }

    public static void EmptyArray()
    {
        var a = new (string, int)[0];
        assert a.Length == 0;
    }
}
