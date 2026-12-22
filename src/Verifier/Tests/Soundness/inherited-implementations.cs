// The implementations that a type does not declare itself as the implementation of an interface: a static method that implements
// a 'static abstract' member, and a member inherited from a base class that does not implement the interface. The callers of the
// interface assume its contract, so the implementation is proved against it, or the type is refused. Every member of verified
// code has a contract, even without clauses.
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

public sealed class StaticExplicit : IStaticSource
{
    static int IStaticSource.Make() => 0;                           //! InheritedPostconditionMightNotHold
}

// A call through the type parameter reaches every implementation, so a cycle through it is a recursion.
public sealed class StaticLoop : IStaticSource
{
    public static int Make() => StaticVia.Make<StaticLoop>();       //! TerminationMightFail
}

public static class StaticVia
{
    public static int Make<T>() where T : IStaticSource
        ensures result > 0
        => T.Make();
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

// The base class implements the interface with other nullable annotations, so its member is proved against a weaker contract.
public interface INullableSource<T>
{
    T Get();
}

public class NullableBase : INullableSource<string?>
{
    public string? Get() => null;
}

public sealed class NonNullDerived : NullableBase, INullableSource<string>  //! NotSupportedInVerifiedCode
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
