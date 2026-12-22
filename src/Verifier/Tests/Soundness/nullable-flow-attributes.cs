// The nullable flow attributes [MaybeNull], [MaybeNullWhen] and [AllowNull]. They let a member leave null where its type excludes
// it, and the caller learns no more than they say: a value that may be null is never assumed not null, and [MaybeNullWhen(b)]
// only gives the fact on the other result. An override or an implementation cannot weaken what the member it replaces promises.
#nullable enable

using System.Diagnostics.CodeAnalysis;

public static class FlowOut
{
    public static bool TryGet<T>([MaybeNullWhen(false)] out T value)
    {
        value = default!;
        return false;
    }

    public static bool TryGetString([MaybeNullWhen(false)] out string value)
    {
        value = null!;
        return false;
    }

    public static bool Found([MaybeNullWhen(false)] out string value)
    {
        value = "found";
        return true;
    }

    public static bool IsMissing([MaybeNullWhen(true)] out string value)
    {
        value = null!;
        return true;
    }

    public static void Clear<T>([MaybeNull] out T value)
    {
        value = default!;
    }

    // [MaybeNullWhen] speaks of a result of type bool.
    public static int NotBool([MaybeNullWhen(false)] out string value)
    {
        value = null!;                                              //! NullForgivingUnproven
        return 0;
    }

    // The contract reads the value with what the attribute says of it.
    public static void ClearChecked([MaybeNull] out string value)
        ensures value.Length == 0                                   //! NullDereference
    {
        value = "";
    }

    public static bool TryLength([MaybeNullWhen(false)] out string value)
        ensures result ==> value.Length > 0
    {
        value = "a";
        return true;
    }

    // Without the attribute, the value of the type is still required.
    public static bool TryGetStrict<T>(out T value)
    {
        value = default!;                                           //! NullForgivingUnproven
        return false;
    }

    public static bool TryGetStringStrict(out string value)
    {
        value = null!;                                              //! NullForgivingUnproven
        return false;
    }

    // The value may only be null on the result that the attribute names.
    public static bool Lies<T>(
        [MaybeNullWhen(false)] out T value)                         //! PostconditionMightNotHold
    {
        value = default!;
        return true;
    }

    public static bool LiesString(
        [MaybeNullWhen(false)] out string value)                    //! PostconditionMightNotHold
    {
        value = null!;
        return true;
    }

    public static bool LiesWhenTrue(
        [MaybeNullWhen(true)] out string value)                     //! PostconditionMightNotHold
    {
        value = null!;
        return false;
    }
}

public static class FlowOutCallers
{
    public static void WhenTrue()
    {
        if (FlowOut.TryGetString(out string? s))
        {
            int n = s.Length;
        }
        else
        {
            int n = s.Length;                                       //! NullDereference
        }
    }

    public static void WhenFalse()
    {
        if (!FlowOut.IsMissing(out string? s))
        {
            int n = s.Length;
        }
        else
        {
            int n = s.Length;                                       //! NullDereference
        }
    }

    public static void Generic<T>()
    {
        if (FlowOut.TryGet(out T? v))
        {
            T w = v;
        }
        else
        {
            T w = v;                                                //! NullForgivingUnproven
        }
    }

    public static int Explicit()
    {
        if (FlowOut.TryGet<string>(out string? s))
            return s.Length;

        return 0;
    }

    public static void Substituted()
    {
        FlowOut.TryGet(out string? s);
        assert s != null;                                           //! AssertionMightNotHold
    }

    public static void Always<T>()
    {
        FlowOut.Clear(out T? v);
        T w = v;                                                    //! NullForgivingUnproven
    }

    // A variable whose type excludes null cannot receive a value that may be null.
    public static void IntoNonNull()
    {
        FlowOut.TryGetString(out string s);                         //! NullForgivingUnproven
    }

    public static void Assumed()
    {
        FlowOut.Found(out string? s);
        assert s != null;                                           //! AssertionMightNotHold
    }
}

public static class FlowResult
{
    [return: MaybeNull]
    public static T FirstOrDefault<T>(T[] a)
    {
        if (a.Length > 0)
            return a[0];

        return default!;
    }

    [return: MaybeNull]
    public static string Find(int key)
    {
        if (key > 0)
            return "found";

        return null!;
    }

    public static string FindStrict(int key)
    {
        if (key > 0)
            return "found";

        return null!;                                               //! NullForgivingUnproven
    }

    public static void Callers(string[] a)
    {
        string? s = Find(1);
        int n = s.Length;                                           //! NullDereference
        string? f = FirstOrDefault(a);
        assert f != null;                                           //! AssertionMightNotHold
    }

    public static void IntoNonNull<T>(T[] a)
    {
        T t = FirstOrDefault(a);                                    //! NullForgivingUnproven
        string s = Find(1);                                         //! NullForgivingUnproven
    }

    // The contract of a pure function is what its callers know of it.
    [return: MaybeNull]
    public static opaque pure string Hidden(int key) => "found";

    public static void PureCallers()
    {
        assert Hidden(0) != null;                                   //! AssertionMightNotHold
    }
}

public sealed class FlowSlot<T>
{
    [MaybeNull]
    public T Peek => default!;
}

public static class FlowSlotCallers
{
    public static void Read(FlowSlot<string> slot)
    {
        string? s = slot.Peek;
        assert s != null;                                           //! AssertionMightNotHold
    }
}

public static class FlowIn
{
    public static int Length([AllowNull] string s) => s == null ? 0 : s.Length;

    public static void Ignore<T>([AllowNull] T x) { }

    public static int Dereference([AllowNull] string s) => s.Length;    //! NullDereference

    public static void Copy<T>([AllowNull] T x)
    {
        T y = x;                                                    //! NullForgivingUnproven
    }

    public static void Callers()
    {
        int n = Length(null);
        Ignore<string>(null);
    }

    public static void Pass<T>()
    {
        Ignore<T>(default);
    }

    // A loop does not make the parameter non-null.
    public static int AfterLoop([AllowNull] string s)
    {
        for (int i = 0; i < 1; i++) { }
        return s.Length;                                            //! NullDereference
    }

    // A reference parameter that receives null must still give back a value of its type.
    public static void Reset([AllowNull] ref string s)
    {
        s ??= "";
    }

    public static void Keep(
        [AllowNull] ref string s)                                   //! PostconditionMightNotHold
    {
    }

    // Also when the member throws: the caller still reads the variable.
    public static void Throws(
        [AllowNull] ref string s, bool fail)                        //! PostconditionMightNotHold
        throws InvalidOperationException
    {
        if (fail)
            throw new InvalidOperationException();

        s = "";
    }
}

// An implementation cannot leave null where the member that it implements promises a value.
public interface IFlowStore
{
    bool TryGet(out string value);

    string Name();

    int Length(string s);
}

public sealed class FlowStore : IFlowStore
{
    public bool TryGet([MaybeNullWhen(false)] out string value)
    {
        value = null!;                                              //! NullForgivingUnproven
        return false;
    }

    [return: MaybeNull]
    public string Name() => null!;                                  //! NullForgivingUnproven

    public int Length(string s) => s.Length;
}

// The callers of the interface do not learn more than it says, and an implementation receives what its interface allows.
public interface IFlowLookup
{
    bool Find([MaybeNullWhen(false)] out string value)
        requires true;

    int Length([AllowNull] string s)
        requires true;
}

public sealed class FlowLookup : IFlowLookup
{
    public bool Find(out string value)
    {
        value = "found";
        return true;
    }

    public int Length(string s) => s.Length;                        //! NullDereference

    public static void Callers(IFlowLookup lookup)
    {
        lookup.Find(out string? v);
        int n = v.Length;                                           //! NullDereference
        int m = lookup.Length(null);
    }
}
