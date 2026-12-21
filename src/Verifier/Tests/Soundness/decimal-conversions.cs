// The remainder and the conversions of the type decimal.
#nullable enable

public enum Level { Low, High }

public static class DecimalConversions
{
    // Toward zero, on both sides.
    public static void Truncation()
    {
        decimal a = 2.9m;
        decimal b = -2.9m;
        int x = (int)a;
        int y = (int)b;
        assert x == 2 && y == -2;
        assert y == -3;                                   //! AssertionMightNotHold
    }

    public static int Rounds(decimal x)
        requires 0 <= x && x <= 100
        ensures x - result <= 0.5m                        //! PostconditionMightNotHold
        => (int)x;

    // The part after the point does not count: 255.9 is a byte, and -0.9 too.
    public static byte Last(decimal x)
        requires -1 < x && x < 256
        => (byte)x;

    public static byte TooFar(decimal x)
        requires -1 < x && x <= 256
        => (byte)x;                                       //! OverflowPossible

    public static int? Lifted(decimal? x)
        requires x == null || 0 <= x && x <= 10
        ensures x == null ==> result == null
        => (int?)x;

    public static int? LiftedBad(decimal? x) => (int?)x;  //! OverflowPossible

    public static Level ToEnum(decimal x)
        requires 0 <= x && x < 2
        ensures result == Level.Low || result == Level.High
        => (Level)x;

    // The sign is the one of the dividend.
    public static void Signs()
    {
        decimal a = -7.5m;
        decimal b = 2;
        assert a % b == -1.5m;
        decimal r = a % b;
        assert r == -1.5m;
        assert r == 0.5m;                                 //! AssertionMightNotHold
    }

    public static decimal Remainder(decimal x, decimal y)
        requires y != 0
        ensures x >= 0 ==> 0 <= result && result <= x
        ensures y > 0 ==> result < y
        ensures result >= 0                               //! PostconditionMightNotHold
        => x % y;

    // An exact quotient, a rounded one and the remainder are three different numbers.
    public static decimal Rebuild(decimal x, decimal y)
        requires 0 <= x && x <= 1000 && 1 <= y && y <= 1000
        ensures result == x                               //! PostconditionMightNotHold
        => x / y * y + x % y;

    public static void NotFalse(decimal x, decimal y)
        requires y != 0
        requires -1000 <= x && x <= 1000
    {
        decimal r = x % y;
        int n = (int)x;
        assert false;                                     //! AssertionMightNotHold
    }

    public static decimal Compound(decimal x)
        requires 0 <= x
        ensures result < 3
    {
        x %= 3;
        return x;
    }
}
