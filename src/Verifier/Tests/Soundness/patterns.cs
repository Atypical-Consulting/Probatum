// The variables of the patterns, and the patterns of the nullable values.
#nullable enable
using System;

public closed record Token
{
    public sealed record Number(int Value) : Token;
    public sealed record Word(string Text) : Token;
}

public class Link
{
    public Link? Next;
}

public static class PatternVariables
{
    // The variable has no value when the test fails. The loop then knows nothing of it.
    public static void LoopAfterMismatch(Token? token)
        requires token == null
    {
        if (!(token is Token.Number number))
        {
            for (int i = 0; i < 2; i++)
            {
            }
        }

        assert false;                                     //! AssertionMightNotHold
    }

    public static void LoopAfterNullMismatch(int? n)
        requires n == null
    {
        if (n is not { } value)
        {
            for (int i = 0; i < 2; i++)
            {
            }

            assert false;                                 //! AssertionMightNotHold
        }
    }

    public static void LoopAfterClassMismatch(object? o)
        requires o == null
    {
        if (o is not Link link)
        {
            for (int i = 0; i < 2; i++)
            {
            }

            assert false;                                 //! AssertionMightNotHold
        }
    }

    public static int LoopAfterMatch(Token token)
        requires token != null
        ensures token is Token.Number ==> result == ((Token.Number)token).Value
    {
        if (token is Token.Number number)
        {
            for (int i = 0; i < 2; i++)
            {
            }

            return number.Value;
        }

        return 0;
    }

    // The exception is not the variable of the filter.
    public static int Filter(int n)
        ensures result == 0 || result == 1
        ensures result == 0                               //! PostconditionMightNotHold
    {
        try
        {
            if (n > 3)
                throw new InvalidOperationException();
        }
        catch (Exception) when (n is > 1 and var big && big > 2)
        {
            return 1;
        }

        return 0;
    }

    public static int NamedFilter(int n)
        requires n > 3
        ensures result == 1
    {
        try
        {
            throw new InvalidOperationException();
        }
        catch (Exception e) when (n is > 1 and var big && big > 2 && e != null)
        {
            return 1;
        }
    }

    public static int Constants(int? n)
        ensures n == null ==> result == 0
        ensures n == 3 ==> result == 1
        ensures n != null && n > 10 ==> result == 2
        ensures result != 3                               //! PostconditionMightNotHold
        => n switch
        {
            null => 0,
            3 => 1,
            > 10 => 2,
            _ => 3,
        };

    public static void NullDoesNotMatch(int? n)
        requires n == null
    {
        assert !(n is > 0) && !(n is <= 0) && n is not 3;
        assert n is <= 0;                                 //! AssertionMightNotHold
    }

    public static int Content(int? n)
        ensures n != null ==> result == n
        ensures n == null ==> result == 0
        => n is int value ? value : 0;

    public static void Defaults(int? n, double? d)
        requires n == null
    {
        assert n.GetValueOrDefault() == 0 && n.GetValueOrDefault(7) == 7;
        int m = n.GetValueOrDefault(4);
        assert m == 4;
        assert d.GetValueOrDefault(1) == 1;               //! AssertionMightNotHold
    }

    public static Token.Number Copy(Token.Number number)
        requires number != null
        ensures result == number with { Value = 5 }
        ensures result == number                          //! PostconditionMightNotHold
        => number with { Value = 5 };
}

public class Chain
{
    public int Count;

    public int Add(int n)
        requires 0 <= n && n <= 10 && 0 <= Count && Count <= 100
        modifies this
        ensures Count == old(Count) + n && result == Count
    {
        Count += n;
        return Count;
    }

    // The call only happens when the object exists.
    public static int? AddTo(Chain? chain, int n)
        requires 0 <= n && n <= 10 && (chain == null || 0 <= chain.Count && chain.Count <= 100)
        modifies chain
        ensures chain == null ==> result == null
        ensures chain != null ==> result == old(chain.Count) + n
        => chain?.Add(n);

    public static void AddOnly(Chain? chain)
        requires chain == null || chain.Count == 5
        modifies chain
    {
        chain?.Add(3);
        assert chain == null || chain.Count == 8;
        assert chain != null;                             //! AssertionMightNotHold
    }

    public static void Precondition(Chain? chain)
        modifies chain
    {
        chain?.Add(3);                                    //! PreconditionMightNotHold
    }
}
