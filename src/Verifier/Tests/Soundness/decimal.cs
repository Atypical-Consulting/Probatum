// The type decimal: the code rounds where the contracts are exact.
#nullable enable

public type Rate = decimal r where 0 <= r && r <= 1;

public type Large = decimal r where r > 1.25m;

public type Nothing = decimal r where r < 0 && r > 0;     //! SubsetTypeMayBeEmpty

public static class DecimalSoundness
{
    // Each operator rounds.
    public static void Rounding(decimal a, decimal b)
        requires 0 <= a && a <= 1000 && 1 <= b && b <= 1000
    {
        decimal sum = a + b;
        decimal difference = a - b;
        decimal product = a * b;
        decimal quotient = a / b;
        assert sum == a + b;                              //! AssertionMightNotHold
        assert difference == a - b;                       //! AssertionMightNotHold
        assert product == a * b;                          //! AssertionMightNotHold
        assert quotient == a / b;                         //! AssertionMightNotHold
    }

    // The rounding is not associative.
    public static bool Associative(decimal a, decimal b, decimal c)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000 && 0 <= c && c <= 1000
        ensures result                                    //! PostconditionMightNotHold
        => (a + b) + c == a + (b + c);

    // A small number can disappear: a sum is not strictly greater.
    public static decimal Grows(decimal a, decimal b)
        requires 0 <= a && a <= 1000 && 0 < b && b <= 1000
        ensures result > a                                //! PostconditionMightNotHold
        => a + b;

    // 1E-28 / 2 is 0.
    public static decimal Half(decimal a)
        requires 0 < a && a <= 1000
        ensures result > 0                                //! PostconditionMightNotHold
        => a / 2;

    public static decimal Compound(decimal a, decimal b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        ensures result >= a
        ensures result == a + b                           //! PostconditionMightNotHold
    {
        a += b;
        return a;
    }

    public static decimal Increment(decimal a)
        requires 0 <= a && a <= 1000
        ensures 1 <= result && result <= 1001
        ensures result == a + 1                           //! PostconditionMightNotHold
    {
        a++;
        return a;
    }

    public static decimal IncrementTooFar(decimal a)
    {
        a++;                                              //! OverflowPossible
        return a;
    }

    public static void CompoundTooFar(decimal a) { a *= 2; }   //! OverflowPossible

    public static decimal Tiny(decimal a)
        requires 0 < a && a <= 1
        => 1 / a;                                         //! OverflowPossible

    // The conditions of the code round too.
    public static bool Condition(decimal a)
        requires 0 <= a && a <= 1000
        ensures result == (a / 3 * 3 == a)                //! PostconditionMightNotHold
    {
        if (a / 3 * 3 == a)
            return true;

        return false;
    }

    // The body of a pure function is code, wherever the call is.
    public static pure decimal Third(decimal a)
        requires 0 <= a && a <= 1000
        => a / 3;

    public static void CallsThird(decimal a)
        requires 0 <= a && a <= 1000
    {
        decimal third = a / 3;
        assert Third(a) == third;
        assert Third(a) == a / 3;                         //! AssertionMightNotHold
    }

    // The clauses of a loop are mathematics.
    public static decimal Loop(decimal step, int n)
        requires 0 <= step && step <= 1 && 0 <= n && n <= 1000
        ensures result >= 0
    {
        decimal total = 0;
        for (int i = 0; i < n; i++)
            invariant 0 <= i && i <= n
            invariant 0 <= total && total <= i
            invariant total == step * i                   //! InvariantMightNotBeMaintained
        {
            total += step;
        }

        return total;
    }

    // A ghost variable is a real number, and a parameter is not.
    public static void Ghost(decimal a)
        requires 0 <= a && a <= 1000
    {
        ghost decimal exact = a / 3;
        assert exact * 3 == a;
        Rounded(exact);                                   //! OverflowPossible
    }

    public static lemma void Rounded(decimal x) { }

    public static lemma void RoundedPair((decimal, int) pair, decimal? option) { }

    public static void GhostPair(decimal a)
        requires 0 <= a && a <= 1000
    {
        RoundedPair((a / 3, 0), null);                    //! OverflowPossible
    }

    public static void GhostOption(decimal a)
        requires 0 <= a && a <= 1000
    {
        RoundedPair((a, 0), a / 3);                       //! OverflowPossible
    }

    public static void GhostSequence(decimal a)
        requires 0 <= a && a <= 1000
    {
        ghost seq<decimal> thirds = [a / 3];
        Rounded(thirds[0]);                               //! OverflowPossible
    }

    // A pattern, a tuple and '??' keep the rounding of the code.
    public static decimal Parts(decimal a, decimal? b)
        requires 0 <= a && a <= 1000 && b == null
        ensures result == a / 3                           //! PostconditionMightNotHold
    {
        var (x, _) = (a / 3, 1);
        return b ?? x;
    }

    public static void Lambda(pure Func<decimal, decimal> f)
        requires f(1m) * 3 == 1
    {
    }

    public static void CallsLambda()
    {
        Lambda(x => x / 3);                               //! PreconditionMightNotHold
    }

    public static ghost decimal Exact(decimal a, decimal b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        => a * b;                                         //! OverflowPossible

    public static decimal Negate(decimal a)
        ensures result == -a
        ensures -result == a
        => -a;

    public static decimal Absolute(decimal a)
        ensures result >= 0
        ensures result == a || result == -a
        => a < 0 ? -a : a;

    public static void Literals()
    {
        assert 1.50m == 1.5m;
        assert 1.50m != 1.51m;
        assert 0.1m + 0.2m == 0.3m;
        assert decimal.MaxValue > 0;
        decimal max = decimal.MaxValue;
        max += 1;                                         //! OverflowPossible
    }

    public static decimal Convert(integer n) => (decimal)n;    //! OverflowPossible

    public static decimal ConvertOk(ulong n)
        ensures result >= 0
        => n;

    public static string Kind(decimal x) => x switch { < 0 => "negative", 0 => "zero", _ => "positive" };

    public static decimal OrZero(decimal? x)
        ensures x == null ==> result == 0
        => x ?? 0;

    public static Rate ToRate(decimal x) => x;            //! SubsetConstraintViolation

    public static decimal Apply(Rate rate, decimal amount)
        requires 0 <= amount
        ensures result <= amount
        => amount * rate;

    public static void Array(decimal[] a)
        requires a.Length > 0
        modifies a
        ensures a[0] == 2.5m
    {
        a[0] = 2.5m;
    }

    public static object Box(decimal x) => x;             //! NotSupportedInVerifiedCode

    public static int Measure(decimal x)
        requires x >= 0
        decreases x                                       //! NotSupportedInVerifiedCode
        => x < 1 ? 0 : Measure(x / 2);

    // The error of a rounding is bounded, and it is not zero.
    public static decimal Approximate(decimal a, decimal b, decimal c)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000 && 0 <= c && c <= 1000
        ensures result - ((a + b) / 3 + c) <= 0.000001m
        ensures (a + b) / 3 + c - result <= 0.000001m
        ensures result <= (a + b) / 3 + c                 //! PostconditionMightNotHold
        => (a + b) / 3 + c;

    public static decimal ApproximateProduct(decimal a, decimal b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        ensures result - a * b <= 0.000001m
        ensures a * b - result <= 0.000001m
        => a * b;

    // The verifier finds no contradiction in what it knows.
    public static void Consistent(decimal a, decimal b, long n)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000 && a * 100 == n
    {
        decimal x = -(a * b) / 3 + n;
        assert false;                                     //! AssertionMightNotHold
    }
}
