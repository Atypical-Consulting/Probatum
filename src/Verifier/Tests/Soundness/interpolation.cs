// The interpolated strings: nothing is known of the text, and the holes run like any other code.
#nullable enable

public class Tally
{
    public int Count;

    public int Next()
        requires Count < 1000
        modifies this
        ensures Count == old(Count) + 1
        ensures result == Count
        => ++Count;
}

public static class InterpolationSoundness
{
    // The current culture can change between two evaluations.
    public static void Again(int x)
    {
        string a = $"{x}";
        string b = $"{x}";
        assert a != null && b != null;
        assert a == b;                                    //! AssertionMightNotHold
    }

    public static void Different(int x)
        requires x > 0
    {
        string a = $"{x}";
        string b = $"-{x}";
        assert a != b;                                    //! AssertionMightNotHold
    }

    // The value of the previous turn is not the one of this turn.
    public static void Loop(int x)
    {
        string last = "";
        int i = 0;
        while (i < 2)
            invariant 0 <= i && i <= 2
            invariant last != null
        {
            string text = $"{x}";
            if (i > 0)
                assert text == last;                      //! AssertionMightNotHold

            last = text;
            i++;
        }
    }

    // The proof must not become contradictory.
    public static void NotFalse(string? s, decimal d)
    {
        string text = $"{s}{d}{true}";
        assert false;                                     //! AssertionMightNotHold
    }

    public static void Effects(Tally t)
        requires t.Count == 0
        modifies t
    {
        string text = $"{t.Next()} {t.Next()}";
        assert t.Count == 2;
        assert t.Count == 0;                              //! AssertionMightNotHold
    }

    public static void Frame(Tally t)
        requires t.Count == 0
    {
        string text = $"{t.Next()}";                      //! ModifiesViolation
    }

    public static string Throws(int x) => $"{(x > 0 ? x : throw new InvalidOperationException())}";   //! UndeclaredException

    // Only one of the two holes runs.
    public static string Choice(int x) => x == 0 ? $"{x}" : $"{10 / x}";

    public static string Both(int x) => $"{x}" + $"{x}";  //! NotSupportedInVerifiedCode

    public static object Boxed(int x) => $"{x}";          //! NotSupportedInVerifiedCode

    public static FormattableString Formattable(int x) => $"{x}";   //! NotSupportedInVerifiedCode

    public static string Ghost(int x)
    {
        ghost int hidden = x;
        return $"{hidden}";                               //! GhostInCompiledCode
    }

    // Two calls with the same arguments would be equal, whatever the culture.
    public static pure string Pure(int x) => $"{x}";      //! NotSupportedInVerifiedCode

    public static pure string PureBlock(int x)
    {
        string text = $"{x}";                             //! NotSupportedInVerifiedCode
        return text;
    }

    // The value of a proof does not reach the compiled code, and it is as unknown.
    public static lemma void Lemma(int x)
        ensures false                                     //! PostconditionMightNotHold
    {
        ghost string text = $"{x}";
    }

    public static pure string PureImpure(Tally t) => $"{t.Next()}";   //! ImpureCallInContract
}
