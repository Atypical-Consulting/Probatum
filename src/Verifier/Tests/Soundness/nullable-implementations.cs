// An implementation or an override whose nullable annotations are weaker than the member it replaces. Its callers through the
// interface or the base class assume what that member says: the result excludes null where any member that it replaces excludes
// it, and a parameter receives null where any of them admits it. C# only warns (CS8764, CS8765, CS8766, CS8767).
#nullable enable

public interface INullRet
{
    string Name();

    void Take(string? s);
}

// The result may be null where the interface promises a value, and the parameter receives what the interface allows.
public sealed class NullRet : INullRet
{
    public string? Name() => null;                                      //! NullForgivingUnproven

    public void Take(string s) { int n = s.Length; }                    //! NullDereference
}

public sealed class ExplicitNullRet : INullRet
{
    string? INullRet.Name() => null;                                    //! NullForgivingUnproven

    void INullRet.Take(string s) { int n = s.Length; }                  //! NullDereference
}

// Annotations that match or are stronger are proved as before, and so is a parameter that checks what it receives.
public sealed class StrictRet : INullRet
{
    public string Name() => "name";

    public void Take(string? s) { int n = s == null ? 0 : s.Length; }
}

public sealed class CheckedRet : INullRet
{
    public string? Name() => "name";

    public void Take(string s) { int n = s == null ? 0 : s.Length; }
}

public static class NullRetCallers
{
    public static int Use(INullRet r) => r.Name().Length;

    public static void Pass(INullRet r) => r.Take(null);
}

// The substituted type argument says what the interface promises.
public interface IGet<T>
{
    T Get();
}

public sealed class GetString : IGet<string>
{
    public string? Get() => null;                                       //! NullForgivingUnproven
}

public sealed class GetNullable : IGet<string?>
{
    public string? Get() => null;
}

// The same holds for an override, and for the members that the overridden member replaces in turn.
public abstract class BaseRet
{
    public abstract string Name();

    public abstract void Take(string? s);
}

public class Override : BaseRet
{
    public override string? Name() => null;                             //! NullForgivingUnproven

    public override void Take(string s) { int n = s.Length; }           //! NullDereference
}

public class Middle : BaseRet
{
    public override string Name() => "name";

    public override void Take(string? s) { }
}

public sealed class Last : Middle
{
    public override string? Name() => null;                             //! NullForgivingUnproven

    public override void Take(string s) { int n = s.Length; }           //! NullDereference
}

// A property and the value of its setter.
public interface INamed
{
    string Label { get; }

    string? Note { set; }
}

public sealed class Named : INamed
{
    public string? Label => null;                                       //! NullForgivingUnproven

    public string Note { set { int n = value.Length; } }                //! NullDereference
}

// A ref parameter that receives null in the interface may receive it here, and gives back the value of its own type.
public interface IRefTake
{
    void Swap(ref string? s);
}

public sealed class RefTake : IRefTake
{
    public void Swap(ref string s)
    {
        int n = s.Length;                                               //! NullDereference
        s = "";
    }
}

// A ref parameter that may receive null still gives back the value of its own type.
public sealed class RefKeep : IRefTake
{
    public void Swap(ref string s) { }                                  //! PostconditionMightNotHold
}

// Stronger annotations than the interface: a result that excludes null, a parameter that admits it.
public interface ILoose
{
    string? Find();

    void Put(string s);
}

public sealed class Strong : ILoose
{
    public string Find() => "found";

    public void Put(string? s) { int n = s == null ? 0 : s.Length; }

    public static int Use(Strong s) => s.Find().Length;
}

// What a member replaced says reaches the members that replace it in turn, through an annotation that C# warns about.
public class LooseMiddle : BaseRet
{
    public override string? Name() => "name";

    public override void Take(string s) { int n = s == null ? 0 : s.Length; }
}

public sealed class LooseLast : LooseMiddle
{
    public override string? Name() => null;                             //! NullForgivingUnproven

    public override void Take(string s) { int n = s.Length; }           //! NullDereference
}

// [return: MaybeNull] in the member replaced admits null.
public abstract class MaybeRet
{
    [return: System.Diagnostics.CodeAnalysis.MaybeNull]
    public abstract string Name();
}

public sealed class MaybeRetNull : MaybeRet
{
    public override string? Name() => null;
}

// A type parameter: T? does not admit what T excludes.
public interface IMake<T>
{
    T Make(T x);
}

public sealed class Maker<T> : IMake<T>
{
    public T? Make(T? x) => x;                                          //! NullForgivingUnproven
}

// The value that an async member gives through its task.
public interface IAsyncName
{
    System.Threading.Tasks.Task<string> NameAsync();
}

public sealed class AsyncName : IAsyncName
{
    public async System.Threading.Tasks.Task<string?> NameAsync() => null;  //! NullForgivingUnproven
}
