namespace Bank;

/// <summary>Outside of the proofs, like the code of a project that does not use the contracts: the guards protect the account from it.</summary>
[NotVerified]
public static class Program
{
    public static void Main()
    {
        var account = new Account();
        account.Deposit(100);
        Console.WriteLine($"30 withdrawn: {account.TryWithdraw(30)}, balance {account.Balance}");
        Console.WriteLine($"90 withdrawn: {account.TryWithdraw(90)}, balance {account.Balance}");

        try
        {
            account.Deposit(-5);
        }
        catch (ArgumentOutOfRangeException)
        {
            Console.WriteLine("A negative deposit is refused");
        }
    }
}
