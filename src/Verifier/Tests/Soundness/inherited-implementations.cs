// The implementations that a type does not declare itself as the implementation of an interface: a static method that implements
// a 'static abstract' member, and a member inherited from a base class that does not implement the interface. The callers of the
// interface assume its contract, so the implementation is proved against it, or the type is refused.
#nullable enable

using System.Diagnostics.CodeAnalysis;

public interface IStaticSource
{
    static abstract int Make()
        ensures result > 0;
}

public sealed class StaticBad : IStaticSource
{
    public static int Make() => 0;                                  //! InheritedPostconditionMightNotHold
}

public sealed class StaticGood : IStaticSource
{
    public static int Make() => 1;
}

public class StaticBase
{
    public static int Make() => 0;
}

public sealed class StaticInherited : StaticBase, IStaticSource     //! NotSupportedInVerifiedCode
{
}

public interface IInheritedSource
{
    int Get()
        ensures result > 0;
}

public class InheritedBase
{
    public int Get() => 0;
}

public sealed class InheritedDerived : InheritedBase, IInheritedSource  //! NotSupportedInVerifiedCode
{
}

// The base class implements the interface itself, so its member is proved against the contract.
public class ImplementingBase : IInheritedSource
{
    public int Get() => 1;
}

public sealed class ImplementingDerived : ImplementingBase, IInheritedSource
{
}

// The derived class declares the implementation again.
public sealed class RedeclaringDerived : InheritedBase, IInheritedSource
{
    public new int Get() => 1;
}

// The nullable flow attributes: a static or an inherited implementation cannot give back null where the interface promises a value.
public interface IStaticFlow
{
    static abstract string Name();

    static abstract int Length([AllowNull] string s)
        requires true;
}

public sealed class StaticFlow : IStaticFlow
{
    [return: MaybeNull]
    public static string Name() => null!;                           //! NullForgivingUnproven

    public static int Length(string s) => s.Length;                 //! NullDereference
}

public interface IInheritedFlow
{
    string Name();
}

public class InheritedFlowBase
{
    [return: MaybeNull]
    public string Name() => null!;
}

public sealed class InheritedFlow : InheritedFlowBase, IInheritedFlow  //! NotSupportedInVerifiedCode
{
}

public static class InheritedCallers
{
    public static void Use(IInheritedSource source)
    {
        int n = source.Get();
        assert n > 0;
    }

    public static void UseStatic<T>() where T : IStaticSource
    {
        int n = T.Make();
        assert n > 0;
    }

    public static int UseName<T>() where T : IStaticFlow
        => T.Name().Length;
}
