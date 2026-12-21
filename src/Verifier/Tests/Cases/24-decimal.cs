// 24 — decimal : arrondi, exactitude, débordement, conversions
// Rappel : un contrat parle du nombre exact, le code compilé arrondit comme l'exécution.

public static class Decimals
{
    // OK : l'arrondi conserve l'ordre
    public static decimal Deposit(decimal balance, decimal amount)
        requires 0 <= balance && balance <= 1000000
        requires 0 <= amount && amount <= 1000000
        ensures balance <= result && result <= 2000000
        => balance + amount;

    // ÉCHEC : le résultat est arrondi, il n'est pas toujours la somme exacte
    public static decimal AddBad(decimal a, decimal b)
        requires 0 <= a && a <= 1000000 && 0 <= b && b <= 1000000
        ensures result == a + b                           //! PostconditionMightNotHold
        => a + b;

    // OK : une somme en centimes est exacte
    public static decimal AddCents(decimal a, decimal b)
        requires exists long cents => a + b == cents / 100m
        ensures result == a + b
        => a + b;

    // ÉCHEC : 1 / 3 est arrondi
    public static void Third()
    {
        decimal one = 1;
        decimal third = one / 3;
        assert 0 < third && third < 1;
        assert third * 3 == 1;                            //! AssertionMightNotHold
    }

    // ÉCHEC : un résultat hors de l'intervalle lève OverflowException, même dans unchecked
    public static decimal Square(decimal x) => unchecked(x * x);   //! OverflowPossible

    // OK
    public static decimal Discount(decimal price, decimal rate)
        requires 0 <= price
        requires 0 <= rate && rate <= 1
        ensures 0 <= result && result <= price
        => price * rate;

    // ÉCHEC : division par zéro
    public static decimal Average(decimal total, int count)
        requires 0 <= total && total <= 1000
        requires count >= 0
        => total / count;                                 //! DivisionByZero

    // OK
    public static decimal AverageOk(decimal total, int count)
        requires 0 <= total && total <= 1000
        requires count > 0
        ensures 0 <= result && result <= total
        => total / count;

    // OK : la conversion depuis un entier est exacte
    public static decimal FromCents(long cents)
        ensures result * 100 == cents
        => cents / 100m;

    // ÉCHEC : la partie entière peut ne pas tenir dans un int, même dans unchecked
    public static int ToInt(decimal x) => unchecked((int)x);   //! OverflowPossible

    // OK : la conversion supprime les décimales
    public static int WholeUnits(decimal amount)
        requires 0 <= amount && amount <= 1000000
        ensures result <= amount && amount < result + 1
        => (int)amount;

    // OK : le reste est exact
    public static decimal Fraction(decimal amount)
        requires 0 <= amount
        ensures 0 <= result && result < 1
        ensures result == amount - (decimal)(integer)amount
        => amount % 1;

    // ÉCHEC
    public static decimal Remainder(decimal x, decimal y) => x % y;   //! DivisionByZero

    // OK : arrondir un prix aux cinq centimes inférieurs
    public static decimal ToFiveCents(decimal price)
        requires 0 <= price && price <= 1000000
        ensures 0 <= result && result <= price
        => price - price % 0.05m;
}

// OK : le champ ghost donne le nombre exact de centimes
public class Purse
{
    private decimal _balance;
    private ghost long _cents;

    invariant _balance * 100 == _cents;
    invariant 0 <= _cents && _cents <= 1000000000;

    public pure decimal Balance
        ensures result >= 0
        => _balance;

    public bool Add(long cents)
        requires 0 < cents && cents <= 1000000
        modifies this
        ensures result ==> Balance == old(Balance) + cents / 100m
    {
        decimal amount = cents / 100m;
        if (_balance + amount > 10000000)
            return false;

        _balance += amount;
        _cents += cents;
        return true;
    }
}

public static class DecimalGuards
{
    // ÉCHEC : le guard calcule avec l'arrondi, et pas la condition
    public static void Guarded(decimal a, decimal b)
        requires a * b > 1 otherwise ArgumentException    //! OverflowPossible
    {
    }

    // OK
    public static void GuardedOk(decimal a)
        requires a > 1.5m otherwise ArgumentException
    {
    }
}
