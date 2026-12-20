// 20 — contrats hors bande : spécifier la BCL sans toucher à son code

contracts for System.Math
{
    public static int Abs(int value)
        requires value != int.MinValue otherwise OverflowException
        ensures result >= 0
        ensures result == value || result == -value;

    public static int Max(int a, int b)
        ensures result >= a && result >= b
        ensures result == a || result == b;
}

contracts for System.Collections.Generic.List<T>
{
    public ghost seq<T> Model { get; }

    public List()
        ensures Model == [];

    public int Count { get ensures result == Model.Length; }

    public T this[int index]
    {
        get
            requires 0 <= index && index < Count otherwise ArgumentOutOfRangeException
            ensures result == Model[index];
    }

    public void Add(T item)
        modifies this
        ensures Model == old(Model) + [item];
}

public static class OutOfBandClient
{
    // OK : s'appuie sur le contrat de Math.Abs
    public static int Distance(int a, int b)
        requires 0 <= a && a <= 1000 && 0 <= b && b <= 1000
        ensures result >= 0
        => Math.Abs(a - b);

    // ÉCHEC
    public static int AbsAny(int x) => Math.Abs(x);       //! PreconditionMightNotHold

    // OK : List<T> modélisée par une seq
    public static void Lists()
    {
        var l = new System.Collections.Generic.List<int>();
        l.Add(42);
        assert l.Count == 1;
        assert l[0] == 42;
    }

    // ÉCHEC : liste peut-être vide
    public static int FirstOf(System.Collections.Generic.List<int> l)
        => l[0];                                          //! PreconditionMightNotHold
}

// ÉCHEC : contrat pour un membre inexistant
contracts for System.Math
{
    public static int Abss(int value)                     //! ContractTargetNotFound
        ensures result >= 0;
}
