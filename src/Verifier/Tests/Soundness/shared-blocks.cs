// The blocks that several paths enter: each path sees its own copy of the loops, of the switches and of the labels.
#nullable enable
using System;

public static class SharedBlocks
{
    public static int LoopInFinally(bool b, int n)
        requires 0 <= n
    {
        try
        {
            if (b)
                return 1;
        }
        finally
        {
            int i = 0;
            while (i < n)
            {
                i++;
            }
        }
        assert !b;
        assert false;                                     //! AssertionMightNotHold
        return 2;
    }

    public static int ForInFinally(bool b, int n)
        requires 0 <= n
        ensures result == 1                               //! PostconditionMightNotHold
    {
        try
        {
            if (b)
                return 1;
        }
        finally
        {
            for (int i = 0; i < n; i++) { }
        }
        return 2;
    }

    public static int SwitchInFinally(bool b, int n)
        ensures b ==> result == 1
    {
        try
        {
            if (b)
                return 1;
        }
        finally
        {
            switch (n)
            {
                case 3:
                    break;
                default:
                    break;
            }
        }
        assert b;                                         //! AssertionMightNotHold
        return 2;
    }

    // Two "throw" statements reach the same "catch" block, with two values.
    public static int LoopInCatch(int a, int n)
        requires 0 <= n
        ensures a == 1 ==> result == 1
        ensures result == 1                               //! PostconditionMightNotHold
    {
        int r = 0;
        try
        {
            if (a == 1)
            {
                r = 1;
                throw new ArgumentException();
            }
            r = 2;
            if (a == 2)
                throw new ArgumentException();
        }
        catch (ArgumentException)
        {
            for (int i = 0; i < n; i++) { }
            return r;
        }
        return 1;
    }
}
