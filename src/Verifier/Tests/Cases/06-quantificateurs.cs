// 06 — forall / exists / ==> / <==> / triggers

public static class Quantifiers
{
    // OK : quantificateur borné à deux variables, compilable
    public static pure bool IsSorted(int[] a)
        reads a
        => forall i in 0..a.Length, j in 0..a.Length => i < j ==> a[i] <= a[j];

    // OK : forall et exists dans les postconditions
    public static int Max(int[] a)
        requires a.Length > 0
        ensures forall k in 0..a.Length => a[k] <= result
        ensures exists k in 0..a.Length => a[k] == result
    {
        int m = a[0];
        for (int i = 1; i < a.Length; i++)
            invariant 1 <= i && i <= a.Length
            invariant forall k in 0..i => a[k] <= m
            invariant exists k in 0..i => a[k] == m
        {
            if (a[i] > m) m = a[i];
        }
        return m;
    }

    // ÉCHEC : exists non établi
    public static int MaxBad(int[] a)
        requires a.Length > 0
        ensures forall k in 0..a.Length => a[k] <= result
        ensures exists k in 0..a.Length => a[k] == result   //! PostconditionMightNotHold
        => int.MaxValue;

    // OK : équivalence
    public static pure bool IsPositive(int x)
        ensures result <==> x > 0
        => x > 0;

    public static pure integer Twice(integer x) => 2 * x;

    // OK : quantificateur non borné avec trigger explicite
    public static void Triggers()
    {
        assert forall integer x [trigger Twice(x)] => Twice(x) - x == x;
        assert Twice(21) == 42;
    }

    // Avertissement : aucun trigger possible (arithmétique seule)
    public static void NoTrigger()
    {
        assert forall integer x => x + 0 == x;            //! warning NoTriggerFound
    }

    // ÉCHEC : contrat mal formé (index hors bornes)
    public static void IllFormed(int[] a)
        requires forall k in 0..a.Length + 1 => a[k] >= 0   //! IndexOutOfRange
    { }

    // ÉCHEC : quantificateur non borné dans du code compilé
    public static bool NotCompilable()
        => forall integer x => x * x >= 0;                //! QuantifierNotCompilable
}
