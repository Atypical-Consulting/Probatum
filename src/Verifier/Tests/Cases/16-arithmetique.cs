// 16 — arithmétique : débordements, unchecked, conversions, division
// Rappel : arithmétique mathématique dans les contrats, vérifiée dans le code.

public static class Arithmetic
{
    // OK : le contrat parle de la somme mathématique
    public static int Add(int a, int b)
        requires int.MinValue <= a + b && a + b <= int.MaxValue
        ensures result == a + b
        => a + b;

    // ÉCHEC
    public static int AddBad(int a, int b) => a + b;      //! OverflowPossible

    // OK : unchecked = arithmétique modulaire, assumée
    public static int Hash(int h, int x) => unchecked(h * 31 + x);

    // OK : la sémantique modulaire est modélisée exactement
    public static void Wrap()
    {
        int m = int.MaxValue;
        assert unchecked(m + 1) == int.MinValue;
    }

    // OK : milieu sans débordement
    public static int Mid(int lo, int hi)
        requires 0 <= lo && lo <= hi
        ensures result == (lo + hi) / 2
        => lo + (hi - lo) / 2;

    // ÉCHEC : le bug classique de la recherche dichotomique
    public static int MidBad(int lo, int hi)
        requires 0 <= lo && lo <= hi
        => (lo + hi) / 2;                                 //! OverflowPossible

    // OK : integer est non borné
    public static integer Big(integer x)
        ensures result > x
        => x + 1;

    // ÉCHEC : division par zéro
    public static int Div(int a, int b)
        requires a >= 0
        => a / b;                                         //! DivisionByZero

    // ÉCHEC : conversion qui tronque
    public static byte ToByte(int x) => (byte)x;          //! OverflowPossible

    // OK
    public static byte ToByteOk(int x)
        requires 0 <= x && x <= 255
        => (byte)x;

    // OK : division tronquée comme en C#, y compris dans les contrats
    public static void Truncation()
    {
        assert -7 / 2 == -3;
        assert -7 % 2 == -1;
    }
}
