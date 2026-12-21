// Two spans can be windows on the same array.
#nullable enable
using System;

public static class SpanTraps
{
    public static void Aliased(Span<int> a, Span<int> b)
        requires a.Length > 0 && b.Length > 0
        requires a[0] == 1
        modifies b
    {
        b[0] = 2;
        assert a[0] == 1;                                 //! AssertionMightNotHold
    }

    public static void Overlap(int[] a)
        requires a.Length == 10
        modifies a
    {
        var left = a.AsSpan(0, 6);
        var right = a.AsSpan(5);
        left[5] = 1;
        right[0] = 2;
        assert a[5] == 2;
        assert left[5] == 1;                              //! AssertionMightNotHold
    }

    public static void SeenFromTheArray(int[] a)
        requires a.Length == 4
        modifies a
    {
        a[2] = 1;
        ReadOnlySpan<int> s = a;
        a[2] = 5;
        assert s[2] == 5;
        assert s[2] == 1;                                 //! AssertionMightNotHold
    }

    public static void Write(Span<int> s)
        requires s.Length > 0
        modifies s
    {
        s[0] = 3;
    }

    // The callee can write every element of its span.
    public static void AfterTheCall(int[] a)
        requires a.Length == 4
        modifies a
        ensures a[0] == old(a[0])
    {
        Write(a.AsSpan(2));
        assert a[1] == old(a[1]);
        assert a[3] == old(a[3]);                         //! AssertionMightNotHold
    }

    // The first span ends where the second one begins, and not after.
    public static void Boundary(int[] a)
        requires a.Length == 4
        modifies a
    {
        a[2] = 7;
        Write(a.AsSpan(2, 1));
        assert a[2] == 7;                                 //! AssertionMightNotHold
    }

    // An array and one of its spans are two names for the same elements.
    public static void ArrayInTheFrame(int[] a, Span<int> s)
        requires a.Length > 0 && s.Length > 0
        modifies s
    {
        a[0] = 1;                                         //! ModifiesViolation
    }

    public static pure int Head(ReadOnlySpan<int> s)
        requires s.Length > 0
        reads s
        => s[0];

    public static void PureInTwoHeaps(Span<int> s)
        requires s.Length > 1
        modifies s
    {
        int head = Head(s);
        s[1] = 9;
        assert Head(s) == head;
        s[0] = 9;
        assert Head(s) == head;                           //! AssertionMightNotHold
    }

    // A function that reads a part must not read the rest.
    public static pure int Last(ReadOnlySpan<int> s)
        requires s.Length > 1
        reads s.Slice(0, 1)
        => s[s.Length - 1];                               //! ReadsViolation

    public static void Frame(Span<int> s)
        requires s.Length > 0
        modifies s
    {
        foreach (int item in s)
        {
            s[0] = item;                                  //! CollectionModifiedDuringIteration
        }
    }

    // A slice of zero elements can begin at the end, and not after it.
    public static void Ends(Span<int> s)
        requires s.Length == 3
    {
        var empty = s[3..];
        assert empty.IsEmpty;
        var wrong = s[4..];                               //! IndexOutOfRange
    }

    public static void Reversed(Span<int> s)
        requires s.Length == 3
    {
        var wrong = s[2..1];                              //! IndexOutOfRange
    }

    public static void FromTheEnd(Span<int> s)
        requires s.Length == 3
        modifies s
    {
        s[^3] = 1;
        assert s[0] == 1;
        s[^0] = 1;                                        //! IndexOutOfRange
    }

    public static void Negative(Span<int> s, int start, int length)
        requires start >= 0 && start <= s.Length
    {
        var wrong = s.Slice(start, length);               //! IndexOutOfRange
    }

    public static void OfNull(int[]? a)
        requires a == null
    {
        var wrong = a.AsSpan(1);                          //! IndexOutOfRange
    }

    public static void NegativeStackAlloc(int n)
    {
        Span<int> s = stackalloc int[n];                  //! OverflowPossible
        assert s.Length == n;
    }

    // Two allocations are two arrays, and the second one does not change the first one.
    public static void TwoBuffers()
    {
        Span<int> a = [1, 2, 3];
        Span<int> b = [1, 2, 3];
        b[0] = 5;
        assert a[0] == 1 && a.Length == 3;
        assert b[0] == 1;                                 //! AssertionMightNotHold
    }

    // The copy reads the source before it writes the target.
    public static void OverlappingCopy(int[] a)
        requires a.Length == 3 && a[0] == 1 && a[1] == 2 && a[2] == 3
        modifies a
    {
        a.AsSpan(0, 2).CopyTo(a.AsSpan(1));
        assert a[0] == 1 && a[1] == 1 && a[2] == 2;
        assert a[2] == 1;                                 //! AssertionMightNotHold
    }

    public static void TooShort(Span<int> source, Span<int> target)
        modifies target
    {
        source.CopyTo(target);                            //! PreconditionMightNotHold
    }

    public static Span<int> Make()
        ensures result.Length == 1 && result[0] == 4
    {
        var a = new int[1];
        a[0] = 4;
        return a;
    }

    // The array of the result did not exist before the call.
    public static void FromACall(int[] a)
        requires a.Length == 1
        modifies a
    {
        a[0] = 1;
        var s = Make();
        assert s[0] == 4;
        assert false;                                     //! AssertionMightNotHold
    }

    // The elements of a covariant array are not the ones of the declared type.
    public static void Covariant(string[] a)
    {
        ReadOnlySpan<object> s = a;                       //! NotSupportedInVerifiedCode
    }

    public static void Reference(Span<int> s)
        requires s.Length > 0
        modifies s
    {
        ref int item = ref s[0];                          //! NotSupportedInVerifiedCode
        item = 1;
    }
}

// A span of an owned array gives access to the state of the invariant.
public class SpanOwner
{
    private readonly owned int[] _items = new int[2];

    invariant _items.Length == 2 && _items[0] == 0;

    public Span<int> Leak() => _items;                    //! OwnedObjectEscapes
}
