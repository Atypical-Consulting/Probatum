// 04 — invariants de boucle (while, for)

public static class Loops
{
    // OK
    public static int CountUp(int n)
        requires n >= 0
        ensures result == n
    {
        int i = 0;
        while (i < n)
            invariant 0 <= i && i <= n
            decreases n - i
        {
            i++;
        }
        return i;
    }

    // OK : recherche linéaire, decreases inféré (a.Length - i)
    public static int IndexOf(int[] a, int x)
        ensures -1 <= result && result < a.Length
        ensures result >= 0 ==> a[result] == x
        ensures result == -1 ==> forall k in 0..a.Length => a[k] != x
    {
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i && i <= a.Length
            invariant forall k in 0..i => a[k] != x
        {
            if (a[i] == x) return i;
        }
        return -1;
    }

    // ÉCHEC : invariant faux à l'entrée
    public static void BadEntry(int n)
        requires n >= 0
    {
        int i = 0;
        while (i < n)
            invariant i >= 1                              //! InvariantMightNotHoldOnEntry
        {
            i++;
        }
    }

    // ÉCHEC : invariant non préservé (i peut dépasser n)
    public static void BadMaintained(int n)
        requires n >= 0 && n < 1000
    {
        int i = 0;
        while (i < n)
            invariant 0 <= i && i <= n                    //! InvariantMightNotBeMaintained
        {
            i += 2;
        }
    }

    // ÉCHEC : invariant trop faible pour la postcondition
    public static int TooWeak(int n)
        requires n >= 0
        ensures result == n                               //! PostconditionMightNotHold
    {
        int i = 0;
        while (i < n)
            invariant i >= 0
        {
            i++;
        }
        return i;
    }
}
