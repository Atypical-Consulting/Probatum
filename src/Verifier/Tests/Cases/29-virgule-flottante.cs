// 29 — double et float
// Rappel : les opérateurs arrondissent, dans le code comme dans les contrats. Un double peut être un infini ou NaN.
#nullable enable

public static class FloatingPoint
{
    // OK : une borne sur les opérandes donne une borne sur le résultat
    public static double Discount(double price, double rate)
        requires 0 <= price && price <= 1000000
        requires 0 <= rate && rate <= 1
        ensures 0 <= result && result <= price
        => price * rate;

    // OK : l'assertion cite 200, le nombre exact qui borne la somme arrondie
    public static double Average(double a, double b)
        requires 0 <= a && a <= 100
        requires 0 <= b && b <= 100
        ensures 0 <= result && result <= 100
    {
        double sum = a + b;
        assert sum <= 200;
        return sum / 2;
    }

    // ÉCHEC : l'addition des double n'est pas exacte
    public static void Rounded(double a)
        requires 0 <= a && a <= 1000
    {
        assert a + 0.1 - 0.1 == a;                        //! AssertionMightNotHold
    }

    // ÉCHEC : x peut être NaN, qui est différent de lui-même
    public static double Same(double x)
        ensures result == x                               //! PostconditionMightNotHold
        => x;

    // OK
    public static double SameNumber(double x)
        requires !double.IsNaN(x)
        ensures result == x
        => x;

    // ÉCHEC : le diviseur peut être nul
    public static double Ratio(double part, double total) => part / total;   //! DivisionByZero

    // OK
    public static double RatioOk(double part, double total)
        requires 0 <= part && part <= total
        requires 1 <= total && total <= 1000000
        ensures 0 <= result && result <= 1
        => part / total;

    // ÉCHEC : la valeur peut être trop grande, ou ne pas être un nombre
    public static int Round(double x) => (int)(x + 0.5);  //! OverflowPossible

    // OK
    public static int RoundOk(double x)
        requires 0 <= x && x <= 1000
        ensures 0 <= result && result <= 1001
        => (int)(x + 0.5);

    // OK : le maximum d'un tableau sans NaN
    public static double Max(double[] a)
        requires a.Length > 0
        requires forall i in 0..a.Length => !double.IsNaN(a[i])
        ensures forall i in 0..a.Length => a[i] <= result
        ensures exists i in 0..a.Length => a[i] == result
    {
        double max = a[0];
        for (int i = 1; i < a.Length; i++)
            invariant 1 <= i && i <= a.Length
            invariant forall k in 0..i => a[k] <= max
            invariant exists k in 0..i => a[k] == max
        {
            if (a[i] > max)
                max = a[i];
        }
        return max;
    }

    // ÉCHEC : un float a moins de chiffres qu'un double
    public static float Narrow(double x)
        requires 0 <= x && x <= 1
        ensures 0 <= result && result <= 1
        ensures result == x                               //! PostconditionMightNotHold
        => (float)x;
}
