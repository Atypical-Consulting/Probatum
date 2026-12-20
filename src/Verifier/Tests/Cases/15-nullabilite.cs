// 15 — nullabilité : les NRT deviennent des garanties prouvées
#nullable enable

public static class Nullability
{
    // OK
    public static int Len(string s) => s.Length;

    // OK : test avant déréférencement
    public static int LenOrZero(string? s)
        ensures s == null ==> result == 0
        => s == null ? 0 : s.Length;

    // ÉCHEC : erreur, et non plus avertissement
    public static int LenBad(string? s) => s.Length;      //! NullDereference

    // ÉCHEC : l'opérateur ! doit être justifié
    public static int Bang(string? s) => s!.Length;       //! NullForgivingUnproven

    // OK : ! justifié par la précondition
    public static int BangOk(string? s)
        requires s != null
        => s!.Length;

    // ÉCHEC : null! est un mensonge
    public static string Liar() => null!;                 //! NullForgivingUnproven

    // ÉCHEC : trou classique des NRT, les éléments valent null
    public static string FirstOfNew()
    {
        string[] a = new string[3];                       //! NonNullArrayNotInitialized
        return a[0];
    }

    // OK : les deux formes d'initialisation complète
    public static string FirstOfLiteral()
    {
        string[] a = ["x", "y"];
        return a[0];
    }

    public static string FirstOfCreate(int n)
        requires n > 0
    {
        string[] a = Arrays.Create(n, i => "item");
        return a[0];
    }

    // ÉCHEC : la lambda passée à un pure Func doit être totale
    public static string[] CreateBad(int n, string?[] src)
        requires n >= 0
        => Arrays.Create(n, i => src[i]!);               //! LambdaNotPure

    // OK : passage d'un nullable vérifié à un non-nullable
    public static int Forward(string? s)
        requires s != null
        => Len(s);

    // ÉCHEC
    public static int ForwardBad(string? s) => Len(s);    //! PreconditionMightNotHold
}

public class Person
{
    public string Name;

    public Person() { }                                   //! NonNullFieldNotInitialized
}
