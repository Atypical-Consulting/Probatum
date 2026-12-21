// 31 — itérateurs
// Rappel : le contrat d'un itérateur décrit la suite de ses éléments (`result`, de type seq<T>) et la fin de l'itération.
// Dans son corps, `result` est la suite des éléments déjà produits. Un autre code s'exécute à chaque yield return.
#nullable enable
using System.Collections.Generic;

public class WatchedCounter
{
    public int Count;
    public readonly int Capacity;
}

public static class Iterators
{
    // OK : la suite est connue élément par élément
    public static IEnumerable<int> Range(int start, int count)
        requires 0 <= count && start + count <= int.MaxValue
        ensures result.Length == count
        ensures forall int i in 0..count => result[i] == start + i
    {
        for (int k = 0; k < count; k++)
            invariant 0 <= k && k <= count
            invariant result.Length == k
            invariant forall int i in 0..k => result[i] == start + i
        {
            yield return start + k;
        }
    }

    // OK : yield break termine la suite
    public static IEnumerable<int> Before(int[] values, int limit)
        ensures forall i in 0..result.Length => result[i] < limit
    {
        for (int k = 0; k < values.Length; k++)
            invariant 0 <= k
            invariant forall i in 0..result.Length => result[i] < limit
        {
            int value = values[k];
            if (value >= limit)
                yield break;

            yield return value;
        }
    }

    // ÉCHEC : un élément de trop
    public static IEnumerable<int> Two()
        ensures result.Length == 1                        //! PostconditionMightNotHold
    {
        yield return 1;
        yield return 2;
    }

    // ÉCHEC : le compteur a pu changer pendant le yield return
    public static IEnumerable<int> Watch(WatchedCounter counter)
        requires counter.Count > 0
    {
        int capacity = counter.Capacity;
        yield return counter.Count;
        assert counter.Capacity == capacity;
        assert counter.Count > 0;                         //! AssertionMightNotHold
    }

    // OK : la boucle connaît les éléments, et leur nombre à la fin
    public static int Sum(int count)
        requires 0 <= count && count <= 1000
        ensures result == count
    {
        int sum = 0;
        foreach (int value in Range(5, count))
            ghost index i
            invariant sum == i
        {
            assert value == 5 + i;
            sum++;
        }

        return sum;
    }

    // ÉCHEC : la précondition de l'itérateur est celle d'un appel ordinaire
    public static void SumBad(int count)
    {
        foreach (int value in Range(5, count)) { }        //! PreconditionMightNotHold
    }

    // OK : récursion
    public static IEnumerable<int> Down(int n)
        requires n >= 0
        ensures result.Length == n
        decreases n
    {
        if (n == 0)
            yield break;

        yield return n;
        foreach (int value in Down(n - 1))
            ghost index i
            invariant result.Length == i + 1
        {
            yield return value;
        }
    }

    // ÉCHEC : l'itérateur doit se terminer
    public static IEnumerable<int> Forever()
    {
        while (true)                                      //! TerminationMightFail
        {
            yield return 1;
        }
    }

    // ÉCHEC : hors périmètre v1, un itérateur est parcouru là où il est appelé
    public static void Keep()
    {
        IEnumerable<int> values = Range(0, 3);            //! NotSupportedInVerifiedCode
    }

    // ÉCHEC : hors périmètre v1, la boucle pourrait modifier la liste
    public static IEnumerable<int> Copy(List<int> values)
    {
        foreach (int value in values)
            yield return value;                           //! NotSupportedInVerifiedCode
    }
}
