// 19 — héritage : contrats d'interface, override, Liskov
// Les ensures sont hérités par conjonction. Un override peut affaiblir requires.

public interface IShape
{
    pure integer Area()
        ensures result >= 0;
}

// OK : hérite du contrat sans le répéter
public sealed class Square : IShape
{
    public readonly int Side;

    public Square(int side)
        ensures Side == side
    {
        Side = side;
    }

    public pure integer Area() => (integer)Side * Side;
}

// ÉCHEC : l'implémentation viole le contrat de l'interface
public sealed class BrokenShape : IShape
{
    public pure integer Area() => -1;                     //! InheritedPostconditionMightNotHold
}

public static class ShapeClient
{
    // OK : raisonnement via l'interface seule
    public static void Use(IShape s)
    {
        assert s.Area() >= 0;
    }
}

public class Base
{
    public virtual int F(int x)
        requires x > 0
        ensures result > 0
        => x;
}

// OK : précondition affaiblie, postcondition renforcée
public class Weaker : Base
{
    public override int F(int x)
        requires x > -10
        ensures x > 0 ==> result == x
        => x > 0 ? x : 1;
}

// ÉCHEC : précondition renforcée
public class Stronger : Base
{
    public override int F(int x)
        requires x > 10                                   //! OverridePreconditionTooStrong
        => x;
}

// ÉCHEC : viole la postcondition héritée
public class Looser : Base
{
    public override int F(int x) => 0;                    //! InheritedPostconditionMightNotHold
}

public static class BaseClient
{
    // OK : appel virtuel, seul le contrat de Base compte
    public static int Call(Base b)
        ensures result > 0
        => b.F(5);
}
