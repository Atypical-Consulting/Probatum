namespace Bank;

/// <summary>An account that can never be overdrawn: the compiler proves it.</summary>
public sealed class Account
{
    public const int Limit = 1_000_000;

    private int _balance;

    invariant 0 <= _balance && _balance <= Limit;

    public pure int Balance => _balance;

    public Account()
        ensures Balance == 0
    {
    }

    public void Deposit(int amount)
        requires 0 < amount && amount <= Limit - Balance otherwise ArgumentOutOfRangeException
        modifies this
        ensures Balance == old(Balance) + amount
    {
        _balance += amount;
    }

    /// <summary>The balance does not change when the amount is too big.</summary>
    public bool TryWithdraw(int amount)
        requires amount > 0 otherwise ArgumentOutOfRangeException
        modifies this
        ensures result == (old(Balance) >= amount)
        ensures Balance == (result ? old(Balance) - amount : old(Balance))
    {
#if !BUG
        if (amount > _balance)
            return false;
#endif

        _balance -= amount;
        return true;
    }
}
