// The dereference of a value of a type parameter. The generic body does not know the type argument, and a `string?` argument
// can be null: `S<string?>(null)` throws a NullReferenceException on `x.ToString()`. The value that a type argument excludes
// (`null[T]`) is not the null of the runtime, so the dereference is refused unless a constraint excludes null.
#nullable enable

using System.Diagnostics.CodeAnalysis;

public interface IShape
{
    int Sides();
}

public sealed class Square : IShape
{
    public int Sides() => 4;
}

public class Cell
{
    public int Content;
}

public static class GenericDereference
{
    public static string S<T>(T x) => x.ToString() ?? "";           //! NotSupportedInVerifiedCode

    public static void Use()
    {
        string? n = null;
        S<string?>(n);
    }

    public static int Shape<T>(T x) where T : IShape? => x.Sides(); //! NotSupportedInVerifiedCode

    // OK: the constraint excludes null.
    public static string NotNull<T>(T x) where T : notnull => x.ToString() ?? "";

    public static string Value<T>(T x) where T : struct => x.ToString() ?? "";

    public static string Reference<T>(T x) where T : class => x.ToString() ?? "";

    public static int Interface<T>(T x) where T : IShape => x.Sides();

    public static int Field<T>(T x) where T : Cell? => x.Content;    //! NotSupportedInVerifiedCode

    public static int FieldNotNull<T>(T x) where T : Cell => x.Content;

    public static void Callers(Square q)
    {
        NotNull("a");
        NotNull(1);
        Value(1);
        Reference("a");
        Interface(q);
    }

    // C# only warns when a type argument that can be null meets a constraint that excludes null.
    public static void NullableArgument()
    {
        string? n = null;
        NotNull<string?>(n);                                         //! NotSupportedInVerifiedCode
    }

    public static void NullableValueArgument()
    {
        NotNull<int?>(1);                                            //! NotSupportedInVerifiedCode
    }

    public static string Forward<U>(U u) => NotNull(u);              //! NotSupportedInVerifiedCode

    public static string ForwardNotNull<U>(U u) where U : notnull => NotNull(u);

    public static void NullableHolder()
    {
        Holder<string?> h = new Holder<string?>(null);               //! NotSupportedInVerifiedCode
    }

    public static string Holders(string s) => new Holder<string>(s).Show();

    // A value that may be null is still checked, whatever the constraint.
    public static string Allowed<T>([AllowNull] T x) where T : notnull
        => x.ToString() ?? "";                                       //! NullDereference

    public static string Maybe<T>(T? x) where T : notnull
        => x.ToString() ?? "";                                       //! NullDereference
}

public sealed class Holder<T> where T : notnull
{
    public T Value;

    public Holder(T value) { Value = value; }

    public string Show() => Value.ToString() ?? "";
}
