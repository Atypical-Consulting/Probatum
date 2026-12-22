// A view of a generic type whose type argument differs in nullability. The members of `Cell<T>` are verified once, for a `T`
// whose fields are not `null[T]`, and a write through a `Cell<string?>` view of a `Cell<string>` puts null there: `Bad("a")`
// throws a NullReferenceException on `c.Get().Length`. C# only warns (CS8619, CS8620), so such a conversion is refused.
#nullable enable

public interface IStore<T>
{
}

public interface ISupply<out T>
{
}

public sealed class Cell<T> : IStore<T>, ISupply<T>
{
    public T Value;

    public Cell(T value) { Value = value; }

    public T Get() => Value;
}

public static class GenericVariance
{
    public static void Clear(Cell<string?> c)
        modifies c
    {
        c.Value = null;
    }

    public static int Bad(string s)
    {
        Cell<string> c = new Cell<string>(s);
        Clear(c);                                                    //! NotSupportedInVerifiedCode
        return c.Get().Length;
    }

    public static void Assignment(Cell<string> c)
    {
        Cell<string?> v = c;                                         //! NotSupportedInVerifiedCode
    }

    public static Cell<string?> Return(Cell<string> c) => c;         //! NotSupportedInVerifiedCode

    public static Cell<string> Narrow(Cell<string?> c) => c;         //! NotSupportedInVerifiedCode

    public static void Interface(Cell<string> c)
    {
        IStore<string?> s = c;                                       //! NotSupportedInVerifiedCode
    }

    public static void Cast(Cell<string> c)
    {
        var v = (Cell<string?>)c;                                    //! NotSupportedInVerifiedCode
    }

    public static void Branch(bool b, Cell<string> c, Cell<string?> n)
    {
        Cell<string?> v = b ? c : n;                                 //! NotSupportedInVerifiedCode
    }

    public static void Tuple(Cell<string> c)
    {
        (Cell<string?>, int) t = (c, 1);                             //! NotSupportedInVerifiedCode
    }

    public static void Make(out Cell<string?> c)
    {
        c = new Cell<string?>(null);
    }

    public static void Out()
    {
        Cell<string> c;
        Make(out c);                                                 //! NotSupportedInVerifiedCode
    }

    public static void Each(Cell<string>[] cells)
    {
        foreach (Cell<string?> c in cells)                           //! NotSupportedInVerifiedCode
        {
        }
    }

    public static void Switch(int k, Cell<string> c, Cell<string?> n)
    {
        Cell<string?> v = k switch { 0 => c, _ => n };               //! NotSupportedInVerifiedCode
    }

    public static void Coalesce(Cell<string?>? m, Cell<string> c)
    {
        Cell<string?> v = m ?? c;                                    //! NotSupportedInVerifiedCode
    }

    public static void Receiver(bool b, Cell<string> c, Cell<string?> n)
        modifies c, n
    {
        (b ? c : n).Value = null;                                    //! NotSupportedInVerifiedCode
    }

    public static void ClearExtension(this Cell<string?> c)
        modifies c
    {
        c.Value = null;
    }

    public static void Extension(Cell<string> c)
        modifies c
    {
        c.ClearExtension();                                          //! NotSupportedInVerifiedCode
    }

    public static void Replace(ref ISupply<string?> s)
    {
        s = new Cell<string?>(null);
    }

    public static void Ref(Cell<string> c)
    {
        ISupply<string> s = c;
        Replace(ref s);                                              //! NotSupportedInVerifiedCode
    }

    public static void Deconstruction(Cell<string> c)
    {
        (Cell<string>, int) t = (c, 1);
        Cell<string?> v;
        int i;
        (v, i) = t;                                                  //! NotSupportedInVerifiedCode
    }

    // OK: a construction used as itself, and the covariance that C# accepts without warning, which cannot write.
    public static int Good(string s)
    {
        Cell<string?> n = new Cell<string?>(null);
        Clear(n);
        Cell<string> c = new Cell<string>(s);
        IStore<string> store = c;
        ISupply<string?> supply = c;
        Cell<string?> v = s.Length > 0 ? n : new Cell<string?>(s);
        return c.Get().Length;
    }
}

