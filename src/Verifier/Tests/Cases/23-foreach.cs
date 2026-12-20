// 23 — foreach avec ghost index
// Dans le corps : x == Model[i]. Après la boucle : i == Model.Length.
// Les contrats de List<T> viennent du fichier 20 (même compilation).
#nullable enable
using System.Collections.Generic;

public static class ForEach
{
    // OK : tableau
    public static integer Sum(int[] a)
        ensures result == sum k in 0..a.Length => a[k]
    {
        integer s = 0;
        foreach (var x in a)
            ghost index i
            invariant s == sum k in 0..i => a[k]
        {
            s += x;
        }
        return s;
    }

    // OK : List<T> munie d'un Model
    public static int CountPositive(List<int> l)
        ensures result == count k in 0..l.Count => l[k] > 0
    {
        int c = 0;
        foreach (var x in l)
            ghost index i
            invariant c == count k in 0..i => l.Model[k] > 0
            invariant c <= i
        {
            if (x > 0) c++;
        }
        return c;
    }

    // ÉCHEC : invariant faux à l'entrée
    public static void BadEntry(int[] a)
    {
        integer s = 0;
        foreach (var x in a)
            ghost index i
            invariant s > 0                               //! InvariantMightNotHoldOnEntry
        {
            s += 1;
        }
    }

    // ÉCHEC : la liste est modifiée pendant son parcours
    public static void Mutate(List<int> l)
        modifies l
    {
        foreach (var x in l)
        {
            l.Add(x);                                     //! CollectionModifiedDuringIteration
        }
    }

    // ÉCHEC : même règle pour les tableaux (plus stricte que C#)
    public static void ZeroAll(int[] a)
        modifies a
    {
        foreach (var x in a)
        {
            a[0] = 0;                                     //! CollectionModifiedDuringIteration
        }
    }

    // OK : sans index ghost, la boucle est vérifiée sans invariant utile
    public static void Touch(int[] a)
    {
        foreach (var x in a)
        {
            assert x == x;
        }
    }
}
