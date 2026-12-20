// 17 — sous-types (subset types)

type Nat = int n where n >= 0;
type Percent = int p where 0 <= p && p <= 100;

// ÉCHEC : type peut-être vide (aucun témoin)
type Never = int x where x != x;                          //! SubsetTypeMayBeEmpty

public static class SubsetTypes
{
    // OK
    public static Nat Half(Nat n) => n / 2;

    // ÉCHEC : n - 1 peut sortir de Nat
    public static Nat Pred(Nat n) => n - 1;               //! SubsetConstraintViolation

    // OK
    public static Nat PredOk(Nat n)
        requires n > 0
        => n - 1;

    // OK
    public static Percent Clamp(int x) => x < 0 ? 0 : x > 100 ? 100 : x;

    // OK : un Nat s'utilise partout où un int est attendu
    public static int ToInt(Nat n) => n;

    // OK : la contrainte est connue sans requires
    public static void Known(Nat n)
    {
        assert n >= 0;
    }

    // ÉCHEC : appel avec une valeur hors du sous-type
    public static Nat CallBad(int x) => Half(x);          //! SubsetConstraintViolation
}
