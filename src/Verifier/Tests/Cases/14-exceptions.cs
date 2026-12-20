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
