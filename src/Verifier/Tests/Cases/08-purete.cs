// 08 — pure / reads / opaque / reveal

public static class Purity
{
    // OK : fonction pure utilisée dans un contrat
    public static pure int Square(int x)
        requires -46340 <= x && x <= 46340
        => x * x;

    public static int SquarePlusOne(int x)
        requires -1000 <= x && x <= 1000
        ensures result == Square(x) + 1
        => x * x + 1;

    public static int Impure(int[] a)
        requires a.Length > 0
        modifies a
    {
        a[0] = 1;
        return 0;
    }

    // ÉCHEC : méthode non pure dans un contrat
    public static void UsesImpure(int[] a)
        requires a.Length > 0
        ensures Impure(a) == 0                            //! ImpureCallInContract
    { }

    // ÉCHEC : une méthode pure ne peut pas écrire
    public static pure int SneakyWrite(int[] a)
        requires a.Length > 0
        reads a
    {
        a[0] = 0;                                         //! WriteInPureMethod
        return a[0];
    }

    // ÉCHEC : une fonction pure doit être totale (jamais d'exception)
    public static pure int Head(int[] a)
        reads a
        => a[0];                                          //! IndexOutOfRange

    // ÉCHEC : lecture d'un tableau sans reads
    public static pure int HeadNoReads(int[] a)
        requires a.Length > 0
        => a[0];                                          //! ReadsViolation

    // opaque : le corps n'est visible qu'après reveal
    public static opaque pure int Secret(int x)
        requires 0 <= x && x <= 1000
        => x + 1;

    // OK
    public static void UseSecret()
    {
        reveal Secret;
        assert Secret(1) == 2;
    }

    // ÉCHEC : sans reveal, seul le contrat est connu
    public static void UseSecretHidden()
    {
        assert Secret(1) == 2;                            //! AssertionMightNotHold
    }
}
