// The equality of the records: the one of the logic must be the one that the program computes.
#nullable enable

public closed record Custom
{
    public sealed record Pair(int A, int B) : Custom
    {
        [NotVerified]
        public bool Equals(Pair? other) => other is not null && A == other.A;

        [NotVerified]
        public override int GetHashCode() => A;
    }
}

public class Opened { }

public closed record Container
{
    public sealed record Of(Opened Content) : Container;
}

public sealed class Plain { }

public closed record Sealed
{
    public sealed record Of(Plain Content, string Name, int[] Items, Sealed? Next) : Sealed;
}

public closed record Nest<T>
{
    public sealed record Of(T Value, Nest<T>? Inner) : Nest<T>;
}

public closed record Endless<T>
{
    public sealed record Of(T Value, Endless<Endless<T>>? Inner) : Endless<T>;
}

public static class Equality
{
    // The program returns true.
    public static bool Declared()
        ensures !result                                   //! PostconditionMightNotHold
        => new Custom.Pair(1, 2) == new Custom.Pair(1, 3);

    // A subclass of Opened can override Equals.
    public static bool Component(Container a, Container b) => a == b;      //! NotSupportedInVerifiedCode
    public static pure bool InPure(Container a, Container b) => a != b;    //! NotSupportedInVerifiedCode
    public static bool Argument(Nest<Opened> a, Nest<Opened> b) => a == b; //! NotSupportedInVerifiedCode
    public static bool Generic<T>(Nest<T> a, Nest<T> b) => a == b;   //! NotSupportedInVerifiedCode

    // The equality of a contract is the mathematical one.
    public static void InContract<T>(Nest<T> a, Nest<T> b)
        requires a == b
    {
        assert b == a;
    }

    public static bool Structural(Sealed a, Sealed b) ensures result == (a == b) => a == b;
    public static bool Numbers(Nest<int> a, Nest<int> b) ensures result == (a == b) => a == b;

    public static bool WithoutEnd(Endless<int> a, Endless<int> b) => a == b; //! NotSupportedInVerifiedCode
}

public class GhostNumbers
{
    ghost int field;
    ghost int Property { get; set; }

    // The arithmetic of the ghost code is not bounded, even in the fields.
    public void Grow(int x)
        modifies this
    {
        field = x + 1;
        field += x;
        field++;
        Property = x + 1;
        Property++;
        assert Property > x;
        assert Property <= 2147483647;                    //! AssertionMightNotHold
    }
}
