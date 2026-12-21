// The nullable value types: their content follows the rules of any other value.
#nullable enable

public class Slot
{
    public int? Value;
    public int Calls;

    public int Next()
        requires Calls < 1000
        modifies this
        ensures Calls == old(Calls) + 1
        ensures Value == old(Value)
        ensures result == Calls
    {
        Calls++;
        return Calls;
    }
}

public static class NullableSoundness
{
    // A byte that contains 1000 would prove anything.
    public static void Narrow()
    {
        int x = 1000;
        byte? b = (byte?)x;                               //! OverflowPossible
    }

    public static byte? Wrapped(int? x)
        ensures x == 256 ==> result == 0
        ensures x == null ==> result == null
        ensures result != 3                               //! PostconditionMightNotHold
        => unchecked((byte?)x);

    public static int? WrappedSum(int? x)
        ensures x == int.MaxValue ==> result == int.MinValue
        => unchecked(x + 1);

    public static void Equality(int? x, int? y)
    {
        assert (x == y) || (x != y);
        assert (x < y) || (x >= y);                       //! AssertionMightNotHold
    }

    public static void NullIsNotZero(int? x)
        requires x != null ==> 0 <= x && x <= 10
    {
        assert x + 1 != 1;                                //! AssertionMightNotHold
        assert x * 0 == 0;                                //! AssertionMightNotHold
    }

    public static bool? And(bool? a, bool? b)
        ensures result == (b & a)
        ensures a == null ==> result == null              //! PostconditionMightNotHold
        => a & b;

    // The operators of decimal round here too.
    public static decimal? Rounded(decimal? a, decimal? b)
        requires a != null && 0 <= a && a <= 1000
        requires b != null && 1 <= b && b <= 1000
        ensures result == a / b                           //! PostconditionMightNotHold
        => a / b;

    public static decimal? Large(decimal? a) => a * a;    //! OverflowPossible

    // The right side runs once, and only when the left one is null.
    public static void Assign(Slot s)
        requires s.Calls == 0
        requires s.Value == null
        modifies s
    {
        s.Value ??= s.Next();
        assert s.Value == 1 && s.Calls == 1;
        s.Value ??= s.Next();
        assert s.Calls == 1;
        assert s.Value == 2;                              //! AssertionMightNotHold
    }

    public static void Frame(Slot s, int? other)
    {
        s.Value ??= 1;                                    //! ModifiesViolation
    }

    public static int? Increment(int? x) => ++x;          //! OverflowPossible

    public static int? PostIncrement(int? x)
        requires x == 1
        ensures result == 2                               //! PostconditionMightNotHold
        => x++;

    // The ghost code has no bound, but the parameter has one.
    public static lemma void Bounded(int? n)
        ensures n == null || n <= int.MaxValue
    {
    }

    public static void Ghost(int x)
    {
        ghost int? small = x;
        ghost int? big = small + 1;
        assert big == x + 1;
    }
}
