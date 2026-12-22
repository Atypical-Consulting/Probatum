// The default value of a type parameter. The callee does not know the type argument, and the caller assumes the facts of
// the substituted type: a `string` result is not null, a `Verdict` result is not the empty union. So the callee must not produce
// `default(T)` where a `T` is expected, since it is null or empty for some type arguments.
#nullable enable

public sealed record Sample(int Value);
public union Verdict(Sample, int);

public sealed class EmptyBox<T>
{
    public T Value;

    public EmptyBox() { }                                                //! NonNullFieldNotInitialized
}

public sealed class FilledBox<T>
{
    public T Value;

    public FilledBox(T value) { Value = value; }

    // OK: a field of type T is not the value that the type argument excludes.
    public T Get() => Value;

    public void Clear()
        modifies this
    {
        Value = default!;                                           //! NullForgivingUnproven
    }
}

public static class GenericDefault
{
    public static T Forgiven<T>() => default!;                      //! NullForgivingUnproven

    public static T Unforgiven<T>() => default;                     //! NullForgivingUnproven

    // A union is a struct: its default is the empty union.
    public static T Zero<T>() where T : struct => default;          //! NullForgivingUnproven

    public static T Element<T>(int n)
        requires n > 0
    {
        T[] a = new T[n];                                           //! NonNullArrayNotInitialized
        return a[0];
    }

    public static T Component<T>(int n)
        requires n > 0
    {
        (T, int)[] a = new (T, int)[n];                             //! NonNullArrayNotInitialized
        return a[0].Item1;
    }

    public static (T, int) Pair<T>() => default;                    //! NullForgivingUnproven

    public static void Callers()
    {
        string s = Forgiven<string>();
        Verdict u = Unforgiven<Verdict>();
        Verdict z = Zero<Verdict>();
        assert s != null && u is not null && z is not null;
        assert false;                                               //! AssertionMightNotHold
    }

    // OK: a parameter of type T has the facts of its type argument.
    public static T Identity<T>(T x) => x;

    public static T First<T>(T[] a) where T : notnull
        requires a.Length > 0
        => a[0];

    public static T? Maybe<T>() => default;

    public static void IdentityCallers(string s, Verdict u)
    {
        string t = Identity(s);
        Verdict v = Identity(u);
        string f = First(new[] { s });
        assert t != null && v is not null && f != null;
        string? m = Maybe<string>();
        assert m != null;                                           //! AssertionMightNotHold
    }

    public static void Iterate<T>(T?[] a)
    {
        foreach (T x in a) { }                                      //! NullForgivingUnproven
    }

    public static void Readers(FilledBox<string> b)
    {
        string s = b.Get();
        assert s != null;
    }

    // A parameter of type T is not assumed different from default(T): an int argument may be 0.
    public static void NotDefault<T>(T x)
        ensures !(x == default(T))                                  //! PostconditionMightNotHold
    {
    }
}
