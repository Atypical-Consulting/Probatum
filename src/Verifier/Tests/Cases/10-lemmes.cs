// 10 — lemma / calc / assert … by / instruction forall

public static class Proofs
{
    public static pure integer Sum(integer n)
        requires n >= 0
        decreases n
        => n == 0 ? 0 : n + Sum(n - 1);

    // OK : lemme par induction
    public static lemma void SumFormula(integer n)
        requires n >= 0
        decreases n
        ensures 2 * Sum(n) == n * (n + 1)
    {
        if (n > 0) SumFormula(n - 1);
    }

    // OK : preuve pas à pas avec calc et indication
    public static lemma void SumStep(integer n)
        requires n >= 0
        ensures 2 * Sum(n + 1) == (n + 1) * (n + 2)
    {
        calc {
            2 * Sum(n + 1);
            == 2 * (n + 1 + Sum(n));
            == 2 * (n + 1) + 2 * Sum(n);
            == { SumFormula(n); }
               2 * (n + 1) + n * (n + 1);
            == (n + 1) * (n + 2);
        }
    }

    // ÉCHEC : étape de calc fausse
    public static lemma void BadCalc(integer n)
        requires n >= 0
    {
        calc {
            2 * Sum(n + 1);
            == 2 * Sum(n) + 1;                            //! CalcStepMightNotHold
        }
    }

    // OK : assert … by limite la portée du lemme
    public static void UseAssertBy()
    {
        assert Sum(10) == 55 by { SumFormula(10); }
    }

    // ÉCHEC : avec fuel = 2, le dépliage ne suffit pas sans lemme
    public static void WithoutLemma()
    {
        assert Sum(100) == 5050;                          //! AssertionMightNotHold
    }

    // ÉCHEC : lemme faux
    public static lemma void FalseLemma(integer n)
        requires n >= 0
        ensures Sum(n) == n                               //! PostconditionMightNotHold
    { }

    // ÉCHEC : un lemme est ghost et ne peut pas modifier le tas
    public static lemma void BadLemma(int[] a)
        requires a.Length > 0
    {
        a[0] = 1;                                         //! WriteInGhostContext
    }

    // OK : instruction forall — applique un lemme à toute une plage
    public static void AllFormulas(integer n)
        requires n >= 0
    {
        forall k in 0..n + 1 ensures 2 * Sum(k) == k * (k + 1)
        {
            SumFormula(k);
        }
        assert 2 * Sum(n) == n * (n + 1);
    }
}
