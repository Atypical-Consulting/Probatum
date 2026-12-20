// Control flow: every path counts, in the order of C#.

public static class ControlFlow
{
    public static int EvaluationOrder(int x)
        requires 0 <= x && x <= 10
        ensures result == x + (x + 1)
    {
        int i = x;
        return i++ + i++;
    }

    public static int EvaluationOrderBad(int x)
        requires 0 <= x && x <= 10
        ensures result == x + x                           //! PostconditionMightNotHold
    {
        int i = x;
        return i++ + i++;
    }

    public static int IndexBeforeValue(int[] a)
        requires a.Length == 2
        modifies a
        ensures a[0] == 1 && a[1] == old(a[1])
    {
        int i = 0;
        a[i++] = i;
        return i;
    }

    public static void ShortCircuit(int[] a, int i)
        requires i >= 0
    {
        if (i < a.Length && a[i] > 0) { }
        if (a[i] > 0 && i < a.Length) { }                 //! IndexOutOfRange
    }

    public static bool ShortCircuitWithEffect(int x)
        requires 0 <= x && x < 10
        ensures result <==> x > 5 && x + 1 > 7
    {
        int i = x;
        return i > 5 && ++i > 7;
    }

    public static int Break(int n)
        requires n >= 0
        ensures result <= 3                               //! PostconditionMightNotHold
    {
        int i = 0;
        while (i < n)
            invariant 0 <= i && i <= n
        {
            if (i == 4) break;
            i++;
        }
        return i;
    }

    public static int Continue(int n)
        requires n >= 0
        ensures result == 0
    {
        int c = 0;
        for (int i = 0; i < n; i++)
            invariant c == 0
        {
            if (i % 2 == 0) continue;
            c = 0;
        }
        return c;
    }

    public static void ContinueForever(int n)
        requires n > 0
    {
        int i = 0;
        while (i < n)                                     //! TerminationMightFail
            invariant 0 <= i && i <= n
        {
            if (i == 3) continue;
            i++;
        }
    }

    public static int Nested(int n)
        requires 0 <= n && n <= 100
        ensures result == n * n
    {
        int c = 0;
        for (int i = 0; i < n; i++)
            invariant 0 <= i && i <= n
            invariant c == i * n
            invariant c <= 10_000
        {
            for (int j = 0; j < n; j++)
                invariant 0 <= j && j <= n
                invariant c == i * n + j
                invariant c <= 10_000
            {
                assert i * n <= 99 * 100;
                c++;
            }
        }
        return c;
    }

    public static int Switch(int x)
        ensures x == 1 ==> result == 10
        ensures x == 2 ==> result == 20
        ensures x > 2 ==> result == 30
        ensures x < 1 ==> result == 0                     //! PostconditionMightNotHold
    {
        switch (x)
        {
            case 1:
                return 10;
            case 2:
                goto case 1000;
            case > 2 when x != 1000:
                return 30;
            case 1000:
                return x == 2 ? 20 : 30;
            default:
                return 1;
        }
    }

    public static int Finally(int x)
        ensures result == 1                               //! PostconditionMightNotHold
    {
        int r = 1;
        try
        {
            if (x > 0) return r;
        }
        finally
        {
            r = 2;
        }
        return r;
    }

    public static int Catch(int x)
        ensures x > 0 ==> result == 1
        ensures x <= 0 ==> result == 3
    {
        int r = 0;
        try
        {
            if (x > 0) throw new System.InvalidOperationException();
            r = 2;
        }
        catch (System.InvalidOperationException)
        {
            return 1;
        }
        finally
        {
            r = 3;
        }
        return r;
    }

    public static void WrongCatch()
    {
        try { throw new System.InvalidOperationException(); }   //! UndeclaredException
        catch (System.ArgumentException) { }
    }

    public static void FinallyThrows()
        throws System.ArgumentException
    {
        try { throw new System.InvalidOperationException(); }
        finally { throw new System.ArgumentException(); }
    }

    public static void AssignedInLoop(int n)
    {
        int x = 0;
        for (int i = 0; i < n; i++)
        {
            x = 1;
        }
        assert x == 0;                                    //! AssertionMightNotHold
    }
}
