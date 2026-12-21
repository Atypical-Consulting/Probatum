// 12 — invariants de classe + ownership (méthodologie A, façon Spec#)
// Sucre syntaxique désucré vers les dynamic frames (fichier 13) :
//   invariant P;          → conjoint de Valid()
//   champ owned           → objet ajouté à Repr
//   méthode publique      → requires Valid() / ensures Valid() implicites
//   modifies this         → modifies Repr
// L'invariant est donc suspendu pendant une méthode, rétabli à la sortie,
// et exigé avant tout appel public sur this.
#nullable enable

public class BoundedStack
{
    private readonly owned int[] items;
    private int count;

    invariant 0 <= count && count <= items.Length;

    public BoundedStack(int capacity)
        requires capacity >= 0
        ensures Count == 0 && Capacity == capacity
    {
        items = new int[capacity];
        count = 0;
    }

    public pure int Count => count;
    public pure int Capacity => items.Length;

    // OK
    public void Push(int x)
        requires Count < Capacity
        modifies this
        ensures Count == old(Count) + 1
        ensures Peek() == x
    {
        items[count] = x;
        count++;
    }

    public pure int Peek()
        requires Count > 0
        => items[count - 1];

    // OK
    public int Pop()
        requires Count > 0
        modifies this
        ensures Count == old(Count) - 1
        ensures result == old(Peek())
    {
        count--;
        return items[count];
    }

    // ÉCHEC : l'invariant est rompu à la sortie
    public void Corrupt()                                 //! InvariantMightNotHoldOnExit
        modifies this
    {
        count = -1;
    }

    // ÉCHEC : appel public pendant que l'invariant est rompu
    public void Reentrant()
        requires Count < Capacity
        modifies this
    {
        count = -1;
        Push(0);                                          //! InvariantMightNotHoldAtCall
        count = 0;
    }

    // ÉCHEC : un objet possédé ne doit pas s'échapper
    public int[] Leak() => items;                         //! OwnedObjectEscapes
}

public static class StackClient
{
    // OK : le client ne voit que le contrat public
    public static void Use()
    {
        var s = new BoundedStack(2);
        s.Push(1);
        s.Push(2);
        assert s.Count == 2;
        int top = s.Pop();
        assert top == 2;
    }

    // ÉCHEC : pile pleine
    public static void Overflow()
    {
        var s = new BoundedStack(1);
        s.Push(1);
        s.Push(2);                                        //! PreconditionMightNotHold
    }
}

// Un invariant qui appelle des fonctions pures : privées ou statiques, elles n'héritent pas de Valid()
public class Gauge
{
    private int level;

    public Gauge() { level = 0; }

    private pure int Level => level;

    public static pure bool InRange(int v) => 0 <= v && v <= 100;

    invariant Level >= 0;
    invariant InRange(level);

    // OK : l'invariant est rétabli
    public void Raise()
        modifies this
    {
        if (level < 100)
            level++;
    }

    // ÉCHEC : l'invariant est violé à la sortie
    public void Drop()                                    //! InvariantMightNotHoldOnExit
        modifies this
    {
        level = -1;
    }
}

// ÉCHEC : une propriété publique suppose Valid(), l'invariant ne peut donc pas s'en servir
public class SelfReferential                             //! InvariantMightNotHoldOnExit
{
    private int level;

    public pure int Level => level;

    invariant Level >= 0;                                 //! InvariantMightNotHoldAtCall
}
