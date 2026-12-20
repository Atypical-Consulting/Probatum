// The class invariants: every public call relies on them.
#nullable enable

public class Cell
{
    public int Value;
}

public class Safe
{
    private owned Cell _cell;
    private Cell _shared;

    invariant _cell.Value >= 0;

    public Safe(Cell shared)
        ensures Value == 0
    {
        _cell = new Cell();
        _shared = shared;
    }

    public pure int Value => _cell.Value;

    public void Reset()
        modifies this
        ensures Value == 0
    {
        _cell.Value = 0;
    }

    public void Spoil()                                   //! InvariantMightNotHoldOnExit
        modifies this
    {
        _cell.Value = -1;
    }

    public void Replace()
        modifies this
        ensures Value == 5
    {
        _cell = new Cell();
        _cell.Value = 5;
    }

    public void Adopt(Cell other)                         //! InvariantMightNotHoldOnExit
        modifies this
    {
        _cell = other;
    }

    public Cell Leak() => _cell;                          //! OwnedObjectEscapes

    public Cell Share() => _shared;                       //! OwnedObjectEscapes

    public void LeakInto(Holder2 h)
        modifies this, h
    {
        h.Cell = _cell;                                   //! OwnedObjectEscapes
    }

    private void Break()
        modifies this
        ensures _cell == old(_cell)
    {
        _cell.Value = -5;
    }

    public void BreakThenUse()
        modifies this
    {
        Break();
        Reset();                                          //! InvariantMightNotHoldAtCall
    }

    public static void Interference(Safe a, Cell c)
        modifies c
    {
        c.Value = -1;
        int x = a.Value;                                  //! InvariantMightNotHoldAtCall
    }

    public static void NoInterference(Safe a, Safe b)
        requires a.Value == 1
        modifies b
    {
        b.Reset();
        assert a.Value == 1;                              //! InvariantMightNotHoldAtCall, AssertionMightNotHold
    }

    public static void Local()
    {
        var a = new Safe(new Cell());
        var b = new Safe(new Cell());
        a.Replace();
        assert b.Value == 0;
        assert a.Value == 5;
        a.Reset();
        assert a.Value == 5;                              //! AssertionMightNotHold
    }
}

public class Holder2
{
    public Cell? Cell;
}

public class Contradiction
{
    private int _x;

    invariant _x > 0;
    invariant _x < 0;

    public Contradiction()                                //! InvariantMightNotHoldOnExit
    {
        _x = 1;
    }
}

public class OutsideRead
{
    private Cell _c;

    invariant _c.Value > 0;                               //! ReadsViolation

    public OutsideRead(Cell c)
        requires c.Value > 0
    {
        _c = c;
    }
}
