// The heap: aliases, frames, allocation.
#nullable enable

public class Box
{
    public int Value;
    public Box? Next;
}

public static class Heaps
{
    public static void Alias(Box a, Box b)
        modifies a, b
        ensures a.Value == 1                              //! PostconditionMightNotHold
        ensures b.Value == 2
    {
        a.Value = 1;
        b.Value = 2;
    }

    public static void AliasArrays(int[] a, int[] b)
        requires a.Length > 0 && b.Length > 0
        modifies a
        ensures b[0] == old(b[0])                         //! PostconditionMightNotHold
    {
        a[0] = 7;
    }

    public static void DifferentTypes(Box a, int[] b)
        requires b.Length > 0
        modifies a
        ensures b[0] == old(b[0])
    {
        a.Value = 7;
    }

    public static void Write(Box a)
        modifies a
    {
        a.Value = 3;
    }

    public static void CallForgets(Box a)
        requires a.Value == 1
        modifies a
    {
        Write(a);
        assert a.Value == 1;                              //! AssertionMightNotHold
    }

    public static void CallKeeps(Box a, Box b)
        requires a != b && b.Value == 1
        modifies a
    {
        Write(a);
        assert b.Value == 1;
    }

    public static void CallOutOfFrame(Box a)
    {
        Write(a);                                         //! ModifiesViolation
    }

    public static Box Fresh()
        ensures fresh(result) && result.Value == 0 && result.Next == null
        => new Box();

    public static void TwoFresh()
    {
        var a = Fresh();
        var b = Fresh();
        assert a != b;
        a.Value = 1;
        assert b.Value == 0;
    }

    public static void NewIsNotOld(Box a)
        modifies a
    {
        var b = new Box();
        assert a != b;
        assert a.Next != b;
        a.Next = b;
        assert a.Next == b;
        assert a.Next != a;
    }

    public static void NextUnknown(Box a)
        modifies a
    {
        if (a.Next != null)
        {
            a.Next.Value = 1;                             //! ModifiesViolation
        }
    }

    public static void NullAfterCall(Box a)
        requires a.Next != null
        modifies a
    {
        Write(a);
        int x = a.Next.Value;                             //! NullDereference
    }

    public static void LoopFrame(int[] a, int[] b)
        requires a != b && b.Length > 0 && b[0] == 5
        modifies a
        ensures b[0] == 5
    {
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i
        {
            a[i] = 0;
        }
    }

    public static void LoopForgets(int[] a)
        requires a.Length > 0 && a[0] == 5
        modifies a
    {
        for (int i = 0; i < a.Length; i++)
            invariant 0 <= i
        {
            a[i] = 5;
        }
        assert a[0] == 5;                                 //! AssertionMightNotHold
    }

    public static pure int Read(Box a) reads a => a.Value;

    public static void PureDependsOnHeap(Box a)
        requires a.Value < 10
        modifies a
    {
        int before = Read(a);
        a.Value++;
        assert Read(a) == before;                         //! AssertionMightNotHold
    }

    public static void UnchangedBad(Box a)
        modifies a
        ensures unchanged(a)                              //! PostconditionMightNotHold
    {
        a.Value = 4;
    }

    static int s_count;

    public static void StaticState()
    {
        s_count = 1;                                      //! ModifiesViolation
    }
}
