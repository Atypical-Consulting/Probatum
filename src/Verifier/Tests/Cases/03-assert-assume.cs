// 03 — assert / assume

public static class AssertAssume
{
    // OK
    public static void Arith(int x)
        requires 0 <= x && x < 1000
    {
        int y = x * 2;
        assert y % 2 == 0;
        assert y < 2000;
    }

    // ÉCHEC : faux pour x >= 500
    public static void BadAssert(int x)
        requires 0 <= x && x < 1000
    {
        assert x * 2 < 1000;                              //! AssertionMightNotHold
    }

    // OK mais signalé : assume admet un fait sans preuve
    public static void WithAssume(int x)
    {
        assume x > 0;                                     //! warning AssumeStatement
        assert x != 0;
    }

    // Soundness : assume false rend tout prouvable, ce qui doit rester visible
    public static void Vacuous()
    {
        assume false;                                     //! warning AssumeStatement
        assert 1 == 2;
    }

    // OK : un assert sert de point d'appui à la suite de la preuve
    public static int Stepwise(int x)
        requires 0 <= x && x <= 10
        ensures result <= 100
    {
        int y = x * x;
        assert y <= 100;
        return y;
    }
}
