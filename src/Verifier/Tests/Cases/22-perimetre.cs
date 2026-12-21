// 22 — périmètre de vérification : code sans contrat, prélude, [NotVerified], hors v1
// Un membre hors périmètre v1 reçoit NotSupportedInVerifiedCode sur sa signature
// (ou sur l'instruction concernée) et son corps n'est pas analysé plus loin.
#nullable enable

public static class Perimeter
{
    // ÉCHEC : la BCL hors prélude n'a pas de contrat
    public static void Log()
    {
        System.Console.WriteLine("hello");                //! MissingContract
    }

    // OK : prélude (string, constructeurs d'exceptions)
    public static void Prelude(string s)
        requires s.Length > 0
        throws ArgumentException
    {
        if (s[0] == ' ') throw new ArgumentException();
    }

    // OK : code non vérifié, libre
    [NotVerified]
    public static void Trace(string msg) => System.Console.WriteLine(msg);

    // ÉCHEC : appel à du code non vérifié qui n'a pas de contrat
    public static void UsesTrace()
    {
        Trace("x");                                       //! MissingContract
    }

    // OK : un membre [NotVerified] avec contrat : le contrat est supposé
    [NotVerified]
    public static int Native(int x)
        ensures result >= 0
        => x < 0 ? 0 : x;

    public static int UsesNative(int x)
        ensures result >= 0
        => Native(x);

    // ÉCHEC : délégué sans contrat
    public static int Apply(System.Func<int, int> f) => f(1);   //! MissingContract

    // OK : un pure Func est pur et total par construction
    public static int ApplyPure(pure System.Func<int, int> f) => f(1);

    // Hors périmètre v1
    public static async System.Threading.Tasks.Task<int> Later()
    {
        await System.Threading.Tasks.Task.Yield();        //! NotSupportedInVerifiedCode
        return 1;
    }

    public static System.Collections.Generic.IEnumerator<int> Gen()  //! NotSupportedInVerifiedCode
    {
        yield return 1;
    }

    private static readonly object gate = new();

    public static void Locked()
    {
        lock (gate) { }                                   //! NotSupportedInVerifiedCode
    }

    public static int Dyn(dynamic d) => d.Value;          //! NotSupportedInVerifiedCode
}
