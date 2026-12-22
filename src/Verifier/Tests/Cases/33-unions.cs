// 33 — unions de C# 15
// Une union est l'un de ses cas, avec son contenu. Le type de l'union veut dire
// « non vide », comme `string` veut dire « non null » : supposé pour un
// paramètre, prouvé là où une valeur est créée.

#nullable enable

public sealed record NotReady(int MissingDays);
public sealed record Reading(decimal Value);
public union Rsi(NotReady, Reading);

public static class Indicator
{
    // OK : conversion depuis un cas
    public static Rsi At(int days)
        requires 0 <= days
        ensures days >= 15 ==> result is Reading
        => days < 15 ? new NotReady(15 - days) : new Reading(50m);

    // OK : At(20) est prouvé être un Reading
    public static void Twenty()
    {
        Rsi r = At(20);
        assert r is Reading;
        assert r is not NotReady;
    }

    // OK : switch exhaustif sans default
    public static bool IsReady(Rsi r)
        ensures result <==> r is Reading
        => r switch
        {
            NotReady => false,
            Reading => true,
        };

    // ÉCHEC : un cas oublié
    public static bool Forgot(Rsi r)
        => r switch                                       //! MatchNotExhaustive
        {
            Reading => true,
        };

    // OK : la précondition rend le match exhaustif
    public static decimal Level(Rsi r)
        requires r is Reading
        => r switch
        {
            Reading x => x.Value,
        };

    // ÉCHEC : instruction switch qui oublie un cas
    public static int Code(Rsi r)
    {
        switch (r)                                        //! MatchNotExhaustive
        {
            case NotReady:
                return 0;
        }

        return 1;
    }

    // OK : instruction switch exhaustive, variable de motif
    public static int Days(Rsi r)
    {
        switch (r)
        {
            case NotReady n:
                return n.MissingDays;
            case Reading:
                return 0;
        }

        return -1;
    }

    // OK : un paramètre n'est jamais vide
    public static bool NeverEmpty(Rsi r)
        ensures result
        => r is not null;

    // OK : le contenu d'un cas
    public static void Content()
    {
        Reading reading = new Reading(3m);
        Rsi r = reading;
        if (r is Reading x)
            assert (object)x == reading;
        else
            assert false;
    }
}

public static class Empty
{
    // ÉCHEC : la valeur vide
    public static Rsi Default() => default(Rsi);          //! NotSupportedInVerifiedCode

    public static Rsi Literal() => default;               //! NotSupportedInVerifiedCode

    // ÉCHEC : un cas null donne la valeur vide
    public static Rsi FromMaybe(Reading? r) => r;         //! NullForgivingUnproven

    // OK : le cas n'est pas null
    public static Rsi FromSure(Reading? r)
        requires r is not null
        => r;

    // ÉCHEC : l'argument peut être vide
    public static bool Caller(Reading? r) => Indicator.IsReady(r);    //! PreconditionMightNotHold

    // ÉCHEC : des éléments vides
    public static Rsi[] Array()
    {
        Rsi[] a = new Rsi[2];                             //! NonNullArrayNotInitialized
        return a;
    }

    // OK : aucun élément, ou des éléments donnés
    public static Rsi[] None() => new Rsi[0];

    public static Rsi[] Given() => [new NotReady(1), new Reading(2m)];
}

public class Holder
{
    public Rsi Current;

    // ÉCHEC : un champ sans valeur
    public Holder() { }                                   //! NonNullFieldNotInitialized

    // OK
    public Holder(Rsi r) { Current = r; }
}

// Des cas qui se recouvrent : un motif teste le type du contenu, et non le cas
// qui a servi à construire l'union.
public class Animal;
public sealed class Dog : Animal;
public union Pet(Animal, Dog);

public union Key(string, IComparable);

public static class Refused
{
    // ÉCHEC : une classe et sa sous-classe
    public static Pet Adopt(Dog d) => d;                  //! NotSupportedInVerifiedCode

    // ÉCHEC : une interface
    public static Key Name(string s) => s;                //! NotSupportedInVerifiedCode

    // ÉCHEC : la propriété Value
    public static object? Raw(Rsi r) => r.Value;          //! NotSupportedInVerifiedCode

    // ÉCHEC : Equals
    public static bool Same(Rsi a, Rsi b) => a.Equals(b); //! NotSupportedInVerifiedCode
}

// Deux cas qui se recouvrent : int se convertit en long.
public union Num(int, long);

public static class Wrapped
{
    // ÉCHEC : une union vide dans une valeur nullable
    public static Rsi? Maybe(Reading? r) => r;            //! NullForgivingUnproven

    // ÉCHEC : new Rsi(r) avec un cas null
    public static Rsi Built(Reading? r) => new Rsi(r);    //! NullForgivingUnproven

    // OK : un motif sans type reconnaît tous les cas
    public static void Any(Rsi r)
    {
        assert r is { };
    }

    // ÉCHEC : des cas qui se recouvrent
    public static Num Small() => 3;                       //! NotSupportedInVerifiedCode

    // ÉCHEC : des tuples dont l'union est vide
    public static (Rsi, int)[] Pairs() => new (Rsi, int)[1];  //! NonNullArrayNotInitialized
}
