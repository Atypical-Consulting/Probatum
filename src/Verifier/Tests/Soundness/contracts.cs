// The contracts that come from elsewhere: interfaces, base classes, 'contracts for', delegates.
#nullable enable

public interface ISource
{
    pure int Size { get; }

    int Next(int limit)
        requires limit > 0
        modifies this
        ensures 0 <= result && result < limit;
}

public class Good : ISource
{
    private int _n;

    public pure int Size => _n;

    public int Next(int limit) => 0;
}

public class Bad : ISource
{
    public pure int Size => 1;

    public int Next(int limit) => limit;                  //! InheritedPostconditionMightNotHold
}

public class Stronger : ISource
{
    public pure int Size => 1;

    public int Next(int limit)
        requires limit > 1                                //! OverridePreconditionTooStrong
        => 1;
}

public class Elsewhere : ISource
{
    private Elsewhere? _other;
    private int _n;

    public pure int Size => 1;

    public int Next(int limit)
    {
        _n = 2;
        if (_other != null)
        {
            _other._n = 1;                                //! ModifiesViolation
        }
        return 0;
    }
}

public abstract class Template
{
    public abstract int Step(int x)
        requires x >= 0
        ensures result > x;

    public int Twice(int x)
        requires x >= 0
        ensures result > x + 1
        => Step(Step(x));

    public int TwiceBad(int x)
        requires x >= 0
        ensures result == x + 2                           //! PostconditionMightNotHold
        => Step(Step(x));
}

public class Identity : Template
{
    public override int Step(int x) => x;                 //! InheritedPostconditionMightNotHold
}

public static class Clients
{
    public static void Use(ISource s)
        modifies s
    {
        int a = s.Next(10);
        assert a < 10;
        int b = s.Next(0);                                //! PreconditionMightNotHold
    }

    public static void SizeChanges(ISource s)
        modifies s
    {
        int before = s.Size;
        s.Next(1);
        assert s.Size == before;                          //! AssertionMightNotHold
    }

    public static pure int Apply(pure Func<int, int> f, int x)
        ensures result == f(x)
        => f(x);

    public static void Lambdas()
    {
        assert Apply((x) => x, 3) == 3;
        assert Apply((x) => x, 3) == 4;                     //! AssertionMightNotHold
    }

    public static void Captured()
    {
        int k = 1;
        int a = Apply(x => k, 0);
        assert a == 1;
        k = 2;
        int b = Apply(x => k, 0);
        assert b == 2;
        assert b == 1;                                    //! AssertionMightNotHold
    }
}
