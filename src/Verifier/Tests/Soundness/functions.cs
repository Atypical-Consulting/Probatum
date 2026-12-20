// The pure functions: a function must not prove itself.
#nullable enable

public static class Functions
{
    public static pure int OwnContract(int x)
        ensures result == 0                               //! PostconditionMightNotHold
        => x;

    public static pure int Loop(int x)
        ensures result == 0
        => Loop(x);                                       //! TerminationMightFail

    public static pure int Even(int x)
        ensures false
        => Odd(x);                                        //! TerminationMightFail

    public static pure int Odd(int x)
        ensures false
        => Even(x);                                       //! TerminationMightFail

    public static lemma void Anything(int x)
        ensures false
    {
        Anything(x);                                      //! TerminationMightFail
    }

    public static lemma void ByContradiction(int x)
        requires x >= 0
        ensures false                                     //! PostconditionMightNotHold
    {
        if (x > 0) ByContradiction(x - 1);
    }

    public static pure integer Factorial(integer n)
        requires n >= 0
        ensures result >= 1
        => n == 0 ? 1 : n * Factorial(n - 1);

    public static void Literal()
    {
        assert Factorial(1) == 1;
        assert Factorial(0) == 2;                         //! AssertionMightNotHold
    }

    public static void NegativeArgument()
    {
        assert Factorial(-1) >= 1;                        //! PreconditionMightNotHold
    }

    public static opaque pure int Hidden() => 3;

    public static void HiddenIsHidden()
    {
        assert Hidden() == 3;                             //! AssertionMightNotHold
    }

    public static void HiddenIsRevealed()
    {
        reveal Hidden;
        assert Hidden() == 3;
    }

    public static pure bool Invalid(int[] a) reads a => a[0] == 1;   //! IndexOutOfRange

    public static void Quantifiers(int[] a)
        requires forall i in 0..a.Length => a[i] > 0
    {
        assert exists i in 0..a.Length => a[i] > 0;       //! AssertionMightNotHold
        assert !(exists i in 0..a.Length => a[i] < 0);
    }

    public static void ForAllStatement()
    {
        forall x in 0..10
            ensures x > 0                                 //! PostconditionMightNotHold
        {
        }
    }

    public static void AssertByDoesNotLeak(int x)
    {
        assert x * x >= 0 by
        {
            assume x == 0;                                //! warning AssumeStatement
        }
        assert x == 0;                                    //! AssertionMightNotHold
    }

    public static void Calc(int x)
        requires x == 2
    {
        calc
        {
            x + 1;
            == 3;
            < 3;                                          //! CalcStepMightNotHold
        }
    }
}
