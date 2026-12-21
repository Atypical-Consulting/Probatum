// The values that no contract describes. Each member is proved: only the warnings of the coverage are expected.
#nullable enable

public closed record Signal
{
    public sealed record NotReady(int MissingDays) : Signal;
    public sealed record Ready(int Distance) : Signal;
}

public static class Components
{
    // The type of the result is described, not what it contains.
    public static pure Signal Forgotten(int day, int price)
        requires 0 <= day && 0 <= price && price <= 1000
        ensures result is Signal.NotReady <==> day < 10
    {
        if (day < 10)
            return new Signal.NotReady(10 - day);                       //! warning NotCoveredByContract
        return price > 500 ? new Signal.Ready(price - 500) : new Signal.Ready(0); //! warning NotCoveredByContract
    }

    public static pure Signal Complete(int day)
        requires 0 <= day
        ensures day < 10 ==> result == new Signal.NotReady(10 - day)
        ensures day >= 10 ==> result == new Signal.Ready(day - 10)
        => day < 10 ? new Signal.NotReady(10 - day) : new Signal.Ready(day - 10);

    public static (int, int) Tuple(int a)
        ensures result.Item1 == a
        => (a, 7);                                                      //! warning NotCoveredByContract
}

public static class Assignments
{
    // The value only takes part in the check of the overflow.
    public static int OnlyChecked(int a)
        requires 0 <= a && a <= 1000
        ensures result >= 0
    {
        int unused = a * 2;                                             //! warning NotCoveredByContract
        return unused - unused + a;
    }

    public static int Described(int a)
        requires 0 <= a && a <= 1000
        ensures result == a * 2 + 1
    {
        int twice = a * 2;
        return twice + 1;
    }

    // The assertion is proved, but no contract needs it.
    public static int UselessAssertion(int a)
        ensures result == a
    {
        int seven = 7;                                                  //! warning NotCoveredByContract
        assert seven > 5;
        return a;
    }

    public static int UsefulAssertion(int a)
        requires 0 <= a && a <= 1000
        ensures result >= a
    {
        int more = a + 3;
        assert more > a;
        return more;
    }

    // One message, not one for the pair and one for each component.
    public static int Pair(int a)
        ensures result == a
    {
        var pair = (a, 7);                                              //! warning NotCoveredByContract
        return a;
    }

    // The value is used on one of the two paths that translate the block.
    public static int OnOnePath(bool fails, int a)
        ensures result == 1
        throws InvalidOperationException
    {
        int state = 0;                                                  //! warning NotCoveredByContract
        try
        {
            if (fails)
                throw new InvalidOperationException();
        }
        finally
        {
            state = 1;
        }

        return state;
    }

    // A definition: there is no contract to compare with.
    public static pure int NoPostcondition(int a)
        requires a < 100
        => a + 1;
}

// The names of their files must be different.
public sealed record Amount(int Value)
{
    public static int operator +(Amount a, int b) => b;
    public static int operator -(Amount a, int b) => b;
}

public static class Memory
{
    // The invariant of the loop is a step of the proof of the contract.
    public static int[] Fill(int n, int value)
        requires 0 <= n
        ensures result.Length == n
        ensures forall k in 0..n => result[k] == value
    {
        var r = new int[n];
        for (int i = 0; i < n; i++)
            invariant 0 <= i && i <= n
            invariant forall k in 0..i => r[k] == value
        {
            r[i] = value;
        }

        return r;
    }

    public static int[] ForgottenContent(int n)
        requires 0 <= n
        ensures result.Length == n
    {
        var r = new int[n];
        for (int i = 0; i < n; i++)                                     //! warning NotCoveredByContract
            invariant 0 <= i && i <= n
        {
            r[i] = 42;                                                  //! warning NotCoveredByContract
        }

        return r;
    }
}

public static class Iterators
{
    // The contract gives the number of the elements, and only the first one.
    public static IEnumerable<int> Two(int a)
        ensures result.Length == 2 && result[0] == a
    {
        yield return a;
        yield return 7;                                                 //! warning NotCoveredByContract
    }
}

public sealed class Counter
{
    private int _count;
    private int _last;

    invariant 0 <= _count && _count <= 100;

    public pure int Count => _count;

    public void Add(int last)
        requires Count < 100
        modifies this
        ensures Count == old(Count) + 1
    {
        _count++;
        _last = last;                                                   //! warning NotCoveredByContract
    }
}
