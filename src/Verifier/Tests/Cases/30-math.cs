// 30 — les contrats de Math et de MathF
// Rappel : 20-contrats-hors-bande.cs remplace ceux de Abs(int) et de Max(int, int).

public static class MathDemo
{
    // OK
    public static long Distance(long a, long b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        ensures 0 <= result && result <= 1000
        ensures a == b ==> result == 0
        => Math.Abs(a - b);

    // ÉCHEC : -long.MinValue n'existe pas
    public static long AbsAny(long x) => Math.Abs(x);       //! PreconditionMightNotHold

    // OK : un membre pur s'utilise dans un contrat
    public static int Smallest(int a, int b, int c)
        ensures result == Math.Min(a, Math.Min(b, c))
        => a <= b && a <= c ? a : b <= c ? b : c;

    public static byte Percent(int value)
        ensures 0 <= value && value <= 100 ==> result == value
        ensures result == 0                               //! PostconditionMightNotHold
        => (byte)Math.Clamp(value, 0, 100);

    // ÉCHEC : les bornes peuvent être dans le mauvais ordre
    public static int Bounded(int value, int low, int high)
        => Math.Clamp(value, low, high);                  //! PreconditionMightNotHold

    // OK
    public static decimal Price(decimal net, decimal rate)
        requires 0 <= net && net <= 1000000 && 0 <= rate && rate <= 1
        ensures 0 <= result && result <= 2000001
        => Math.Round(net * (1 + rate), 2, MidpointRounding.AwayFromZero);

    public static void Rounding(decimal d)
        requires d == 2.5m
    {
        assert Math.Floor(d) == 2 && Math.Ceiling(d) == 3 && Math.Truncate(-d) == -2;
        decimal r = Math.Round(d);
        assert r == 2 || r == 3;
        assert r == 3;                                    //! AssertionMightNotHold
    }

    // OK : la racine d'un nombre positif est un nombre positif
    public static double Norm(double x, double y)
        requires -1000 <= x && x <= 1000 && -1000 <= y && y <= 1000
        ensures 0 <= result && result <= 2000001
        => Math.Sqrt(x * x + y * y);

    // ÉCHEC : NaN pour un nombre négatif
    public static double AnyRoot(double x)
        ensures result >= 0                               //! PostconditionMightNotHold
        => Math.Sqrt(x);

    public static int Cells(double width)
        requires 0 <= width && width <= 1000
        ensures 0 <= result && result <= 1001
        ensures result >= width                           //! PostconditionMightNotHold
        => (int)Math.Ceiling(width);

    // ÉCHEC : NaN n'est pas dans l'ordre
    public static void LargestOrNaN(double a, double b)
    {
        double m = Math.Max(a, b);
        assert double.IsNaN(a) || double.IsNaN(b) || m >= a && m >= b;
        assert m >= a;                                    //! AssertionMightNotHold
    }

    // ÉCHEC : le vérificateur ne connaît que les membres qui ont un contrat
    public static double Sine(double x) => Math.Sin(x);   //! MissingContract
}
