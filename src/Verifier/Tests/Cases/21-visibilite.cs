// 21 — visibilité des contrats
// Un contrat ne mentionne que des membres au moins aussi visibles que la méthode.

public class Wallet
{
    private int balance;

    public pure int Balance => balance;

    // OK : le contrat passe par une propriété pure publique
    public void Deposit(int amount)
        requires amount > 0 && Balance <= int.MaxValue - amount
        modifies this
        ensures Balance == old(Balance) + amount
    {
        balance += amount;
    }

    // ÉCHEC : champ privé dans le contrat d'une méthode publique
    public void Withdraw(int amount)
        requires amount > 0
        requires amount <= balance                        //! ContractVisibilityViolation
        modifies this
    {
        balance -= amount;
    }

    // OK : un contrat privé peut mentionner un champ privé
    private void Reset()
        modifies this
        ensures balance == 0
    {
        balance = 0;
    }

    internal pure int Internal => balance;

    // ÉCHEC : membre internal dans le contrat d'une méthode publique
    public int Read()
        ensures result == Internal                        //! ContractVisibilityViolation
        => balance;

    // OK : le corps d'un prédicat public peut lire du privé
    public pure bool IsEmpty() => balance == 0;

    // OK : un membre ghost public expose un état à la spécification
    public ghost integer Operations;

    public void Count()
        requires Balance >= 0
        modifies this
        ensures Operations == old(Operations) + 1
    {
        Operations = Operations + 1;
    }
}
