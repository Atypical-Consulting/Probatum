// 11 — tas : modifies / reads / fresh / unchanged / aliasing
#nullable enable

public class Cell
{
    public int Value;

    public Cell(int v)
        ensures Value == v
    {
        Value = v;
    }
}

public static class Frames
{
    // OK
    public static void Set(Cell c, int v)
        modifies c
        ensures c.Value == v
    {
        c.Value = v;
    }

    // ÉCHEC : écriture hors du cadre
    public static void SetOther(Cell c, Cell d)
        modifies c
    {
        d.Value = 0;                                      //! ModifiesViolation
    }

    // OK : le cadre de Set garantit que d n'a pas bougé
    public static void Preserve(Cell c, Cell d)
        requires c != d
        modifies c
        ensures d.Value == old(d.Value)
    {
        Set(c, 5);
    }

    // ÉCHEC : sans c != d, d peut être un alias de c
    public static void Alias(Cell c, Cell d)
        modifies c
        ensures d.Value == old(d.Value)                   //! PostconditionMightNotHold
    {
        Set(c, 5);
    }

    // OK : fresh
    public static Cell Make(int v)
        ensures fresh(result)
        ensures result.Value == v
        => new Cell(v);

    // OK : un objet frais n'est l'alias de rien et peut être modifié sans modifies
    public static void UseFresh(Cell c)
    {
        int before = c.Value;
        Cell n = Make(1);
        n.Value = 2;
        assert n != c;
        assert c.Value == before;
    }

    // ÉCHEC : le résultat n'est pas frais
    public static Cell Identity(Cell c)
        ensures fresh(result)                             //! PostconditionMightNotHold
        => c;

    // OK : unchanged
    public static int Read(Cell c)
        ensures unchanged(c)
        ensures result == c.Value
        => c.Value;

    // OK : reads
    public static pure int Get(Cell c)
        reads c
        => c.Value;

    // ÉCHEC : lecture hors du cadre reads
    public static pure int GetBad(Cell c, Cell d)
        reads c
        => d.Value;                                       //! ReadsViolation
}
