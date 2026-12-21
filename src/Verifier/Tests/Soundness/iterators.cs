// The consumer of an iterator and the iterator run in turn: neither knows what the other one does in between.
#nullable enable
using System.Collections.Generic;

public class IteratorCell
{
    public int Value;
}

public static class IteratorTraps
{
    // The iterator still holds the object that it has given.
    public static IEnumerable<IteratorCell> Shared()
        ensures result.Length == 2
        ensures forall i in 0..result.Length => fresh(result[i])
    {
        var cell = new IteratorCell();
        yield return cell;
        cell.Value = 5;
        yield return cell;
    }

    public static void KeepsShared()
    {
        IteratorCell? last = null;
        int known = 0;
        foreach (IteratorCell cell in Shared())
        {
            if (last != null)
                assert last.Value == known;               //! AssertionMightNotHold

            last = cell;
            known = cell.Value;
        }
    }

    // The code after the last element runs too.
    public static IEnumerable<IteratorCell> Tail()
        ensures result.Length == 1
    {
        var cell = new IteratorCell();
        yield return cell;
        cell.Value = 5;
    }

    public static void AfterTheEnd()
    {
        IteratorCell? last = null;
        int known = 0;
        foreach (IteratorCell cell in Tail())
            invariant last == null || last.Value == known
        {
            last = cell;
            known = cell.Value;
        }

        assert last == null || last.Value == known;       //! AssertionMightNotHold
    }

    // The objects that are older than the call keep their state, and the other ones do not.
    public static void Frame(IteratorCell old)
        modifies old
    {
        old.Value = 1;
        var before = new IteratorCell();
        before.Value = 2;
        foreach (IteratorCell cell in Shared())
            invariant old.Value == 1
            invariant before.Value == 2
        {
            assert cell != before;
            assert false;                                 //! AssertionMightNotHold
        }

        assert false;                                     //! AssertionMightNotHold
    }

    // The postcondition holds at the end of the iteration, and not when it begins.
    public static IEnumerable<int> ReadsAtTheEnd(IteratorCell cell)
        ensures result.Length == 1
        ensures cell.Value == 0 ==> result[0] == 0
        ensures cell.Value != 0 ==> result[0] == result[0]
    {
        yield return cell.Value == 0 ? 0 : 0;
    }

    public static IEnumerable<int> Changed(IteratorCell cell)
        ensures result.Length == 1
        ensures result[0] == cell.Value                   //! PostconditionMightNotHold
    {
        yield return cell.Value;
    }

    public static IEnumerable<int> Entry(IteratorCell cell)
        ensures result.Length == 1
        ensures result[0] == old(cell.Value)
    {
        yield return cell.Value;
    }

    public static void ReadsEntry(IteratorCell cell)
        modifies cell
    {
        cell.Value = 3;
        foreach (int value in Entry(cell))
            invariant true
        {
            assert value == 3;
            cell.Value = 4;
            assert value == cell.Value;                   //! AssertionMightNotHold
        }

        assert cell.Value == 3;                           //! AssertionMightNotHold
    }

    // An iterator writes nothing that its caller knows.
    public static IEnumerable<int> Writes(IteratorCell cell)
    {
        cell.Value = 1;                                   //! ModifiesViolation
        yield return 1;
    }

    // The loop can stop before the end.
    public static IEnumerable<int> Three()
        ensures result.Length == 3
        ensures result[0] == 1 && result[1] == 2 && result[2] == 3
    {
        yield return 1;
        yield return 2;
        yield return 3;
    }

    public static int First()
        ensures result == 3                               //! PostconditionMightNotHold
    {
        int count = 0;
        foreach (int value in Three())
            ghost index i
            invariant count == i
        {
            assert value == i + 1;
            count++;
            if (value == 2)
                break;
        }

        return count;
    }

    public static void Types()
    {
        foreach (string text in Texts(null))
            assert text != "";                            //! AssertionMightNotHold
    }

    public static IEnumerable<string> Texts(string? none)
        ensures result.Length == 2
    {
        yield return "a";
        yield return none!;                               //! NullForgivingUnproven
    }

    // The name belongs to the variable of the body.
    public static IEnumerable<int> Shadowed()
        ensures result.Length == 1
    {
        int result = 5;
        assert result == 5;
        yield return result;
    }

    public static IEnumerable<int> Endless(int n)
        decreases n
    {
        yield return n;
        foreach (int value in Endless(n))                 //! TerminationMightFail
            yield return value;
    }

    public static void Measured(IteratorCell cell)
        modifies cell
    {
        foreach (int value in Follows(cell))
            cell.Value++;                                 //! OverflowPossible
    }

    // The loop of the caller moves the end.
    public static IEnumerable<int> Follows(IteratorCell cell)
    {
        for (int i = 0; i < cell.Value; i++)              //! TerminationMightFail
            invariant 0 <= i
        {
            yield return i;
        }
    }

    public static IEnumerable<int> Declared()              //! NotSupportedInVerifiedCode
        throws System.InvalidOperationException
    {
        yield return 1;
        throw new System.InvalidOperationException();
    }

    public static IEnumerable<int> Protected()
    {
        try
        {
            yield return 1;                               //! NotSupportedInVerifiedCode
        }
        finally
        {
        }
    }

    public static void InCompiledCode()
    {
        ghost int n = 0;
        foreach (int value in Three())
            ghost index i
        {
            n = i;
        }
    }

    public static IEnumerable<int> GhostCopy()
        ensures result.Length == 1
    {
        yield return 7;
        ghost seq<int> copy = result;
        assert copy.Length == 1 && copy[0] == 7;
        assert false;                                     //! AssertionMightNotHold
    }

    // An interface can have an iterator behind it, but its contract speaks of the object.
    public static void Lists(IteratorSource source)
    {
        foreach (int value in source.Items()) { }         //! NotSupportedInVerifiedCode
    }

    public static async System.Threading.Tasks.Task Awaits(IteratorCell cell)
    {
        foreach (int value in Entry(cell))
        {
            int before = cell.Value;
            await Pause();
            assert before == cell.Value;                  //! AssertionMightNotHold
        }
    }

    public static async System.Threading.Tasks.Task Pause()
        ensures true
    {
    }

    public static IEnumerable<int> Nested(int n)
        requires 0 <= n && n <= 100
        ensures result.Length == 3 * n
    {
        for (int k = 0; k < n; k++)
            invariant 0 <= k && k <= n
            invariant result.Length == 3 * k
        {
            foreach (int value in Three())
                ghost index i
                invariant result.Length == 3 * k + i
            {
                yield return value;
            }
        }

        assert result.Length == 3 * n - 1;                //! AssertionMightNotHold
    }

    public static IEnumerable<decimal> Converted()
        ensures result.Length == 1 && result[0] == 7
    {
        yield return 7;
    }

    public static void Converts()
    {
        foreach (long value in Three())
            assert value <= 2;                            //! AssertionMightNotHold

        foreach (decimal value in Converted())
            assert value == 7;
    }

    // A property and a pure member give an object, and not its elements.
    public static IEnumerable<int> Items
    {
        get { yield return 1; }                           //! NotSupportedInVerifiedCode
    }

    public static pure IEnumerable<int> Pure()            //! NotSupportedInVerifiedCode
    {
        yield return 1;
    }
}

public abstract class IteratorSource
{
    public abstract IEnumerable<int> Items()
        ensures result != null;
}

public class IteratorOfSource : IteratorSource
{
    public override IEnumerable<int> Items()              //! NotSupportedInVerifiedCode
    {
        yield return 1;
    }
}

public class IteratorWithInvariant
{
    private int _count;

    invariant 0 <= _count;

    public IEnumerable<int> Count()
        ensures true
    {
        yield return _count;
        assert _count >= 0;                               //! AssertionMightNotHold
    }

    public int Use()
        modifies this
        ensures result >= 0
    {
        foreach (int value in Count())
            invariant _count >= 0
        {
            assert _count >= 0;
            _count = 5;
        }

        return _count;
    }
}
