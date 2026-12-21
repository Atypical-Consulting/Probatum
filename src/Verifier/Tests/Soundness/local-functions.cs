// A local function has no contract: each call is replaced by its body, in the state of the call.
#nullable enable
using System;

public type SmallPercent = int p where 0 <= p && p <= 100;

public class LocalTally
{
    public int Total;
    public int Other;

    // The body writes a field: the frame of the member decides.
    public void AddTwice(int x)
        requires 0 <= x && x <= 100 && 0 <= Total && Total <= 1000
        modifies this
        ensures Total == old(Total) + 2 * x
        ensures Total == old(Total) + x                   //! PostconditionMightNotHold
    {
        void Add() => Total += x;
        Add();
        Add();
    }

    public void NoFrame()
    {
        void Add() => Total = 1;                          //! ModifiesViolation
        Add();
    }
}

public static class LocalFunctions
{
    // The captured variables change between the calls, and during them.
    public static void Captures()
    {
        int n = 1;
        int Next() => n++;
        int a = Next();
        n = 10;
        int b = Next();
        assert a == 1 && b == 10 && n == 11;
        assert n == 2;                                    //! AssertionMightNotHold
    }

    // The left operand is read before the call.
    public static void Order()
    {
        int n = 1;
        int Set(int x) { n = x; return x; }
        int a = n + Set(5) + n;
        assert a == 11;
        n = 1;
        n += Set(5);
        assert n == 6;
        assert n == 10;                                   //! AssertionMightNotHold
    }

    // The parameter is a copy, even when it has the name of the variable.
    public static void Shadow(int n)
        requires 0 <= n && n <= 100
    {
        static int Change(int n) { int m = n; n = n + 1; assert old(n) == m; return n + m; }
        int r = Change(n);
        assert r == 2 * n + 1;
        assert n == old(n);
        assert r == n;                                    //! AssertionMightNotHold
    }

    public static int AssignedArgument(int n)
        requires 0 <= n && n <= 100
        ensures result == n + 3
    {
        int Change(int x) => x + (x = 3);
        return Change(n);
    }

    // The error is in the function, at the first call that can fail.
    public static int Overflow(int x)
    {
        int Double(int y) => y + y;                       //! OverflowPossible
        Double(1);
        return Double(x);
    }

    // The function returns, not the member.
    public static int Returns(int x)
        ensures result == 7
        ensures result == 1                               //! PostconditionMightNotHold
    {
        int Sign()
        {
            if (x < 0)
                return -1;
            return 1;
        }
        int s = Sign();
        assert s == 1 || x < 0;
        return 7;
    }

    // An exception goes through the function to the statements around the call, and "return" is then the one of the member.
    public static int Throws(int x)
        ensures x < 0 ==> result == -1
        ensures x >= 0 ==> result == 5
        ensures result == 5                               //! PostconditionMightNotHold
    {
        void Check()
        {
            if (x < 0)
                throw new ArgumentException();
        }
        try
        {
            Check();
        }
        catch (ArgumentException)
        {
            return -1;
        }
        return 5;
    }

    public static void Undeclared(int x)
    {
        void Check()
        {
            throw new ArgumentException();                //! UndeclaredException
        }
        if (x < 0)
            Check();
    }

    // The "finally" block of the function runs before the rest of the member, and the one of the member after it.
    public static int Finally()
        ensures result == 1
    {
        int log = 0;
        int F()
        {
            try
            {
                return log;
            }
            finally
            {
                log = log * 10 + 1;
            }
        }
        int r;
        try
        {
            r = F() + F();
        }
        finally
        {
            log = log * 10 + 2;
        }
        assert log == 112;
        assert log == 211;                                //! AssertionMightNotHold
        return r;
    }

    // Each call has its own loop.
    public static int Loops(int n)
        requires 0 <= n && n <= 100
        ensures result == 3 * n
        ensures result == 2 * n                           //! PostconditionMightNotHold
    {
        int sum = 0;
        void Count(int limit)
            {
            int start = sum;
            while (limit > 0)
                invariant 0 <= limit && limit <= old(limit)
                invariant sum == start + old(limit) - limit
            {
                sum++;
                limit--;
            }
        }
        Count(n);
        Count(n);
        Count(n);
        return sum;
    }

    // The loop of the member sees that the function writes the variable.
    public static void InLoop(int n)
    {
        int count = 0;
        void Increase() => count = 1;
        for (int i = 0; i < n; i++)
        {
            Increase();
        }
        assert count == 0;                                //! AssertionMightNotHold
    }

    public static void Labels()
    {
        int x = 1;
        void Change(int p)
        {
        start:
            x = 2;
            p = 3;
            assert old@start(x) == 1 && old@start(p) == 5;
            assert old@start(p) == 3;                     //! AssertionMightNotHold
        }
        Change(5);
        assert x == 2;
    }

    public static SmallPercent SubsetType(int x)
        requires 0 <= x && x <= 100
    {
        SmallPercent Id(SmallPercent p) => p;
        SmallPercent Bad(int p) => p + 1;                      //! SubsetConstraintViolation
        return Bad(Id(x));
    }

    public static string NonNull(string? s)
    {
        string Id(string t) => t;
        return Id(s);                                     //! PreconditionMightNotHold
    }

    public static int Nested(int x)
        requires 0 <= x && x <= 10
        ensures result == 4 * x
    {
        int Twice(int y)
        {
            int Add(int z) => y + z;
            return Add(y);
        }
        return Twice(Twice(x));
    }

    public static int Recursive(int x)
    {
        int F(int y) => y <= 0 ? 0 : F(y - 1);            //! NotSupportedInVerifiedCode
        return F(x);
    }

    // The member that calls itself through a function must terminate too.
    public static int Descent(int x)
    {
        int F(int y) => Descent(y);                       //! TerminationMightFail
        return F(x);
    }

    public static int DescentOk(int x)
        requires 0 <= x
    {
        int F(int y) => DescentOk(y);
        return x == 0 ? 0 : F(x - 1);
    }

    public static T Generic<T>(T x)
    {
        U Id<U>(U y) => y;
        return Id(x);                                     //! NotSupportedInVerifiedCode
    }

    public static void Reference(int x)
    {
        void Set(ref int y) => y = 1;
        Set(ref x);                                       //! NotSupportedInVerifiedCode
    }

    public static void Value(int x)
    {
        int F() => 1;
        Func<int> f = F;                                  //! NotSupportedInVerifiedCode
    }

    public static pure int Pure(int x)
    {
        int F() => 1;
        return F();                                       //! ImpureCallInContract
    }

    public static void Clause()
    {
        int F() => 1;
        assert F() == 1;                                  //! ImpureCallInContract
    }

    public static void Ghost()
    {
        int n = 0;
        int F() => n = 1;
        ghost int x = F();                                //! WriteInGhostContext
        assert n == 0;
    }

    public static void NotFalse(int x)
    {
        int F(int y) => y;
        F(F(x));
        assert false;                                     //! AssertionMightNotHold
    }
}
