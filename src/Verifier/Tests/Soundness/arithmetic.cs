// The machine integers: the code fails where the mathematics would succeed.

public static class Arithmetic
{
    public static int Negate(int x) => -x;                //! OverflowPossible

    public static int Divide(int x, int y)
        requires y != 0
        => x / y;                                         //! OverflowPossible

    public static int Remainder(int x)
        requires x < 0
        ensures -3 < result && result <= 0
        => x % 3;

    public static int RemainderBad(int x)
        ensures 0 <= result                               //! PostconditionMightNotHold
        => x % 3;

    public static byte Narrow(int x) => (byte)x;          //! OverflowPossible

    public static byte Wrap(int x)
        ensures x == 256 ==> result == 0
        ensures x == -1 ==> result == 255
        => unchecked((byte)x);

    public static int WrapAdd(int x)
        ensures x == int.MaxValue ==> result == int.MinValue
        ensures result > x                                //! PostconditionMightNotHold
        => unchecked(x + 1);

    public static int Compound(int x)
    {
        x += 1;                                           //! OverflowPossible
        return x;
    }

    public static void CompoundByte(byte b)
    {
        b++;                                              //! OverflowPossible
    }

    public static long Widen(int x)
        ensures result == (integer)x * x
        => (long)x * x;

    public static long WidenTooLate(int x) => (long)(x * x);   //! OverflowPossible

    public static uint Unsigned(uint x) => x - 1;         //! OverflowPossible

    public static void GhostValues(int x)
    {
        ghost integer big = x + 1;
        assert big > x;
        ghost int unbounded = x + 1;
        assert unbounded > x;
    }

    // The type of a parameter bounds it, and the type of a ghost variable does not.
    public static lemma void IsBounded(int x) { }

    public static lemma void AreBounded((int, int) pair, int? option) { }

    public static void GhostArguments()
    {
        ghost int max = int.MaxValue;
        IsBounded(max);
        ghost int next = max + 1;
        IsBounded(next);                                  //! OverflowPossible
    }

    public static void GhostChoice(bool b)
    {
        ghost int max = int.MaxValue;
        IsBounded(b ? max + 1 : max);                     //! OverflowPossible
    }

    public static void GhostPair()
    {
        ghost int max = int.MaxValue;
        AreBounded((max + 1, 0), null);                   //! OverflowPossible
    }

    public static void GhostOption()
    {
        ghost int max = int.MaxValue;
        AreBounded((0, 0), max + 1);                      //! OverflowPossible
    }

    public static int FromInteger(integer n) => (int)n;   //! OverflowPossible

    public static char Letter(int i)
        requires 0 <= i && i < 26
        ensures 'a' <= result && result <= 'z'
        => (char)('a' + i);
}
