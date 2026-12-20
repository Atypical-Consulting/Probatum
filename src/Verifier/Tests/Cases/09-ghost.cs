// 09 — ghost : variables, champs, méthodes, types mathématiques

public class GhostCode
{
    // OK : variable ghost, effacée à la compilation
    public static int CountSteps(int n)
        requires 0 <= n && n <= 1000
        ensures result == n
    {
        int i = 0;
        ghost integer steps = 0;
        while (i < n)
            invariant 0 <= i && i <= n
            invariant steps == i
        {
            i++;
            steps = steps + 1;
        }
        assert steps == n;
        return i;
    }

    // ÉCHEC : une valeur ghost ne peut pas influencer le code compilé
    public static int Leak(int n)
    {
        ghost int g = n;
        return g;                                         //! GhostInCompiledCode
    }

    // OK : champ et méthode ghost
    ghost integer history;

    ghost void Bump()
        modifies this
        ensures history == old(history) + 1
    {
        history = history + 1;
    }

    // OK : seq
    public static void Sequences()
    {
        ghost seq<int> s = [1, 2, 3];
        ghost seq<int> t = s + [4];
        assert t.Length == 4;
        assert t[3] == 4;
        assert t[1..3] == [2, 3];
        assert 2 in s;
    }

    // ÉCHEC : index hors bornes sur seq
    public static void SeqOutOfRange()
    {
        ghost seq<int> s = [1, 2, 3];
        assert s[3] == 0;                                 //! IndexOutOfRange
    }

    // OK : set (+ union, * intersection, - différence, <= inclusion)
    public static void Sets()
    {
        ghost set<int> a = [1, 2, 3];
        ghost set<int> b = [3, 4];
        assert a + b == [1, 2, 3, 4];
        assert a * b == [3];
        assert a - b == [1, 2];
        assert [1, 2] <= a;
        assert !(4 in a);
    }

    // OK : multiset (m[x] = multiplicité)
    public static void Multisets()
    {
        ghost multiset<int> m = [1, 1, 2];
        assert m[1] == 2;
        assert m.Count == 3;
    }

    // OK : map
    public static void Maps()
    {
        ghost map<string, int> m = [];
        m = m with { ["a"] = 1 };
        assert "a" in m;
        assert m["a"] == 1;
    }

    // ÉCHEC : clé absente
    public static void MapMissing()
    {
        ghost map<string, int> m = [];
        ghost int v = m["x"];                             //! KeyNotInMap
    }

    // OK : a[..] donne la seq d'un tableau ; permutation prouvée par multiset
    public static void SwapFirstLast(int[] a)
        requires a.Length > 0
        modifies a
        ensures multiset(a[..]) == old(multiset(a[..]))
    {
        (a[0], a[a.Length - 1]) = (a[a.Length - 1], a[0]);
    }
}
