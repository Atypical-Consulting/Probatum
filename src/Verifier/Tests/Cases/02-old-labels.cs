// 02 — old(e) et old@label(e)

public class Counter
{
    public int Value;

    // OK
    public void Increment()
        requires Value < int.MaxValue
        modifies this
        ensures Value == old(Value) + 1
    {
        Value++;
    }

    // ÉCHEC : le corps ajoute 2
    public void IncrementTwice()
        requires Value < int.MaxValue - 1
        modifies this
        ensures Value == old(Value) + 1                   //! PostconditionMightNotHold
    {
        Value += 2;
    }

    // OK : old sur le contenu d'un tableau
    public static void Swap(int[] a, int i, int j)
        requires 0 <= i && i < a.Length && 0 <= j && j < a.Length
        modifies a
        ensures a[i] == old(a[j]) && a[j] == old(a[i])
        ensures forall k in 0..a.Length => k != i && k != j ==> a[k] == old(a[k])
    {
        (a[i], a[j]) = (a[j], a[i]);
    }

    // OK : old@label désigne l'état à un point précis du corps
    public void Labels()
        requires Value < 100
        modifies this
        ensures Value == old(Value) + 3
    {
        Value++;
    mid:
        Value += 2;
        assert Value == old@mid(Value) + 2;
    }

    // ÉCHEC : old n'a pas de sens dans une précondition
    public void OldInRequires()
        requires old(Value) > 0                           //! OldNotAllowedHere
    { }

    // ÉCHEC : label inconnu
    public void UnknownLabel()
    {
        assert Value == old@nowhere(Value);               //! UnknownLabel
    }
}
