// A loop inside of another one is verified like any other loop.
using System;

public static class NestedLoops
{
    public static void Inner()
    {
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                assert false;                             //! AssertionMightNotHold
            }
        }
    }

    public static void AfterInner()
    {
        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
            }

            assert false;                                 //! AssertionMightNotHold
        }
    }

    public static void Obligations(int[] a, int n)
        requires a != null && n >= 0
        modifies a
    {
        int i = 0;
        while (i < 3)
        {
            foreach (int x in a)
            {
                int y = x / n;                            //! DivisionByZero
            }

            for (int j = 0; j < 3; j++)
                a[j] = 0;                                 //! IndexOutOfRange

            i++;
        }
    }

    public static void Invariants(int n)
        requires n > 0
    {
        for (int i = 0; i < n; i++)
        {
            int j = 0;
            while (j < n)
                invariant j == 0                          //! InvariantMightNotBeMaintained
            {
                j++;
            }
        }
    }

    public static void Entry(int n)
    {
        for (int i = 0; i < n; i++)
        {
            int k = 1;
            while (k < n)
                invariant k == 0                          //! InvariantMightNotHoldOnEntry
            {
                k++;
            }
        }
    }

    public static void Termination(int n)
    {
        for (int i = 0; i < 2; i++)
        {
            int j = 0;
            while (j < n)                                 //! TerminationMightFail
            {
            }
        }
    }

    public static void Three(int n)
    {
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                for (int k = 0; k < n; k++)
                    assert i + j + k < 5;                 //! AssertionMightNotHold
            }
        }
    }

    public static void Break(int n)
    {
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                if (j == 1)
                    break;

                if (i == 2)
                    continue;

                assert i != 1;                            //! AssertionMightNotHold
            }
        }
    }

    public static int Multiply(int a, int b)
        requires 0 <= a && a <= 100 && 0 <= b && b <= 100
        ensures result == a * b
        ensures result == a + b                           //! PostconditionMightNotHold
    {
        int total = 0;
        for (int i = 0; i < a; i++)
            invariant 0 <= i && i <= a
            invariant total == i * b
        {
            for (int j = 0; j < b; j++)
                invariant 0 <= j && j <= b
                invariant total == i * b + j
            {
                assert i * b <= 99 * b;
                total++;
            }

            assert (i + 1) * b == i * b + b;
        }

        return total;
    }
}
