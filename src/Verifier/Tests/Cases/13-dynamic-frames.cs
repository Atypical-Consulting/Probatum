// 13 — dynamic frames (méthodologie B, façon Dafny)
// Repr : ensemble ghost des objets qui composent la structure.
// Valid() : invariant explicite. Model : fonction d'abstraction.
#nullable enable

public class IntList
{
    private int[] data;
    private int size;

    public ghost set<object> Repr;
    public ghost seq<int> Model;

    public pure bool Valid()
        reads this, Repr
        => this in Repr && data in Repr
           && 0 <= size && size <= data.Length
           && Model == data[..size];

    // OK
    public IntList()
        ensures Valid() && fresh(Repr)
        ensures Model == []
    {
        data = new int[4];
        size = 0;
        Repr = [this, data];
        Model = [];
    }

    // OK : croissance du tableau, modifies sur la boucle
    public void Add(int x)
        requires Valid() && Model.Length < 1_000_000
        modifies Repr
        ensures Valid() && fresh(Repr - old(Repr))
        ensures Model == old(Model) + [x]
    {
        if (size == data.Length)
        {
            var bigger = new int[data.Length * 2 + 1];
            for (int i = 0; i < size; i++)
                invariant 0 <= i && i <= size
                invariant bigger[..i] == data[..i]
                modifies bigger
            {
                bigger[i] = data[i];
            }
            data = bigger;
            Repr = Repr + [bigger];
        }
        data[size] = x;
        size++;
        Model = Model + [x];
    }

    // OK
    public pure int Get(int i)
        requires Valid() && 0 <= i && i < Model.Length
        reads Repr
        ensures result == Model[i]
        => data[i];

    // ÉCHEC : Model n'est pas mis à jour
    private void AddForgetModel(int x)
        requires Valid() && size < data.Length
        modifies Repr
        ensures Valid()                                   //! PostconditionMightNotHold
    {
        data[size] = x;
        size++;
    }
}

public static class IntListClient
{
    // OK : le client raisonne uniquement sur Model
    public static void Use()
    {
        var l = new IntList();
        l.Add(1);
        l.Add(2);
        assert l.Model == [1, 2];
        assert l.Get(1) == 2;
    }

    // ÉCHEC : Valid() n'est pas garanti
    public static void UseInvalid(IntList l)
    {
        l.Add(1);                                         //! PreconditionMightNotHold
    }
}
