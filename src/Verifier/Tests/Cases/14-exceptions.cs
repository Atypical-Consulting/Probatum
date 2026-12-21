// 14 — exceptions : otherwise / throws … ensures / exceptions déclarées

public class Account
{
    public int Balance;

    // OK : postconditions normale et exceptionnelle
    public void Withdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures Balance == old(Balance) - amount
        throws InvalidOperationException ensures Balance == old(Balance)
    {
        if (amount > Balance) throw new InvalidOperationException();
        Balance -= amount;
    }

    // ÉCHEC : l'état est modifié avant l'exception
    public void WithdrawBad(int amount)
        requires amount > 0 && Balance >= 0
        modifies this
        throws InvalidOperationException ensures Balance == old(Balance)   //! ExceptionalPostconditionMightNotHold
    {
        Balance -= amount;
        if (Balance < 0) throw new InvalidOperationException();
    }

    // ÉCHEC : exception non déclarée
    public void Close()
    {
        throw new NotSupportedException();                //! UndeclaredException
    }

    // ÉCHEC : exception propagée depuis un appel, non déclarée
    public void Forward(int amount)
        requires amount > 0
        modifies this
    {
        Withdraw(amount);                                 //! UndeclaredException
    }

    // OK : l'appelant rattrape l'exception déclarée
    public static bool TryWithdraw(Account a, int amount)
        requires amount > 0
        modifies a
        ensures result ==> a.Balance == old(a.Balance) - amount
        ensures !result ==> a.Balance == old(a.Balance)
    {
        try { a.Withdraw(amount); return true; }
        catch (InvalidOperationException) { return false; }
    }

    // ÉCHEC : otherwise ne dispense pas de prouver la précondition
    public static void CallWithZero(Account a)
        modifies a
    {
        try { a.Withdraw(0); }                            //! PreconditionMightNotHold
        catch (InvalidOperationException) { }
    }
}

// Une classe avec invariant : la postcondition exceptionnelle peut lire ses propriétés pures
public class Shelf
{
    private int onLoan;
    private readonly int copies;

    // Le paramètre a le nom du champ : l'invariant désigne toujours le champ
    public Shelf(int copies)
        requires copies > 0
    {
        this.copies = copies;
    }

    invariant 0 <= onLoan && onLoan <= copies;

    public pure int OnLoan => onLoan;

    // OK : l'invariant est rétabli avant l'exception, la clause peut donc appeler OnLoan
    public void Lend()
        modifies this
        ensures OnLoan == old(OnLoan) + 1
        throws InvalidOperationException ensures OnLoan == old(OnLoan)
    {
        if (onLoan == copies) throw new InvalidOperationException();
        onLoan++;
    }

    // ÉCHEC : l'état change avant l'exception
    public void LendBad()
        modifies this
        throws InvalidOperationException ensures OnLoan == old(OnLoan)    //! ExceptionalPostconditionMightNotHold
    {
        if (onLoan > 0)
        {
            onLoan--;
            throw new InvalidOperationException();
        }
    }
}
