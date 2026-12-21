// 26 — types valeur nullables : opérateurs, conversions, ??=
// Rappel : un opérateur donne null dès qu'un opérande est null, et rien n'est alors calculé.
#nullable enable

public static class Nullables
{
    // OK : null se propage
    public static int? Add(int? a, int? b)
        requires a != null ==> 0 <= a && a <= 1000
        requires b != null ==> 0 <= b && b <= 1000
        ensures (result == null) == (a == null || b == null)
        ensures a != null && b != null ==> result == a.Value + b.Value
        => a + b;

    // ÉCHEC : la somme peut déborder quand les deux valeurs existent
    public static int? AddBad(int? a, int? b) => a + b;   //! OverflowPossible

    // ÉCHEC : le résultat peut être null
    public static int AddValue(int? a)
        requires a != null ==> 0 <= a && a <= 1000
        => (a + 1).Value;                                 //! NullDereference

    // OK, puis ÉCHEC : le diviseur ne compte que s'il existe
    public static int? Ratio(int? total, int? count)
        requires count == null || count > 0
        => total / count;

    public static int? RatioBad(int? total, int count) => total / count;   //! DivisionByZero, OverflowPossible

    // OK : une remise facultative
    public static decimal? Discount(decimal price, decimal? rate)
        requires 0 <= price
        requires rate != null ==> 0 <= rate && rate <= 1
        ensures rate == null ==> result == null
        ensures rate != null ==> 0 <= result && result <= price
        => price * rate;

    // OK : opérateurs unaires
    public static int? Negate(int? x)
        requires x == null || x > int.MinValue
        ensures x == null ==> result == null
        ensures x != null ==> result == -x.Value
        => -x;

    // ÉCHEC : -int.MinValue déborde
    public static int? NegateBad(int? x) => -x;           //! OverflowPossible

    // OK : logique à trois valeurs
    public static void ThreeValues(bool? unknown)
        requires unknown == null
    {
        bool? yes = true;
        bool? no = false;
        assert (yes | unknown) == true;
        assert (no & unknown) == false;
        assert (yes & unknown) == null;
        assert (no | unknown) == null;
        assert !unknown == null;
    }

    // OK : ??= n'évalue sa droite que si la gauche est null
    public static int Cached(int? cache, int value)
        ensures cache != null ==> result == cache.Value
        ensures cache == null ==> result == value
    {
        int? local = cache;
        int content = local ??= value;
        assert local == content;
        return content;
    }

    // OK : affectation composée et incrémentation
    public static int? Steps(int? x)
        requires x == null || 0 <= x && x <= 1000
        ensures x == null ==> result == null
        ensures x != null ==> result == x.Value + 3
    {
        int? y = x;
        y += 2;
        y++;
        return y;
    }

    // ÉCHEC : 1000 n'est pas un byte, que la source ou la cible soit nullable
    public static byte? Narrow(int x) => (byte?)x;        //! OverflowPossible

    public static byte NarrowValue(int? x)
        requires x != null
        => (byte)x;                                       //! OverflowPossible

    public static byte? NarrowBoth(int? x) => (byte?)x;   //! OverflowPossible

    // OK
    public static byte? NarrowOk(int? x)
        requires x == null || 0 <= x && x <= 255
        ensures x != null ==> result == x.Value
        => (byte?)x;

    // OK : conversions sans perte
    public static decimal? Widen(int? x)
        ensures (result == null) == (x == null)
        ensures x != null ==> result == x.Value
        => x;
}
