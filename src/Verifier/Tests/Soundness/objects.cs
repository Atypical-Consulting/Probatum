// Constructors, inheritance and invariants.
#nullable enable

public class Escapes
{
    public string Name;

    public Escapes()
    {
        Register(this);                                   //! NonNullFieldNotInitialized
        Name = "x";
    }

    private static void Register(Escapes e)
    {
        int n = e.Name.Length;
    }
}

public class Animal
{
    public pure virtual int Legs()
        ensures result >= 0
        => 4;
}

public class Bird : Animal
{
    public pure override int Legs() => 2;
}

public static class Zoo
{
    public static void Virtual(Animal a)
    {
        assert a.Legs() >= 0;
        assert a.Legs() == 4;                             //! AssertionMightNotHold
    }

    public static void Cast(object o)
    {
        var a = (Animal)o;                                //! UndeclaredException
    }

    public static void Test(object o)
    {
        if (o is Animal a)
        {
            assert a.Legs() >= 0;
        }
        else
        {
            assert !(o is Bird);
        }
    }
}

public class Wider : Animal
{
    public int Count;

    public void Touch() modifies this { Count = 0; }
}

public class Writer
{
    public int Count;

    public virtual void Run() { }
}

public class WriterChild : Writer
{
    public override void Run()
        modifies this                                     //! ModifiesViolation
    {
        Count = 1;
    }
}

public class Counter2
{
    private int _count;

    invariant _count >= 0;

    public pure int Count => _count;

    public void Decrement()                               //! InvariantMightNotHoldOnExit
        modifies this
    {
        if (_count > int.MinValue) _count--;
    }

    public void Increment()
        requires Count < int.MaxValue
        modifies this
        ensures Count == old(Count) + 1
    {
        _count++;
    }

    public static void Use(Counter2 c, Counter2 d)
        requires c.Count == 1 && d.Count == 1
        modifies c
    {
        c.Increment();
        assert d.Count == 1;                              //! AssertionMightNotHold
    }
}

public class Holder
{
    private owned int[] _items;

    public Holder(int[] items)                            //! InvariantMightNotHoldOnExit
    {
        _items = items;
    }
}
