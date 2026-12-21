// 28 — async / await
// Rappel : le contrat d'une méthode qui retourne une tâche décrit la valeur attendue et la fin de la tâche.
// Pendant un await, un autre code peut modifier tout objet : seuls les valeurs locales et les champs readonly sont conservés.
#nullable enable
using System.Threading.Tasks;

public interface IPrices
{
    Task<decimal> GetPrice(int product)
        requires product > 0
        ensures 0 <= result && result <= 1000
        throws KeyNotFoundException;
}

public class Stock
{
    public int Count;
    public readonly int Capacity;
}

public class Orders
{
    private readonly IPrices _prices;

    public Orders(IPrices prices)
    {
        _prices = prices;
    }

    // OK : le contrat de l'interface donne la valeur attendue
    public async Task<decimal> Total(int product, int quantity)
        requires product > 0
        requires 0 <= quantity && quantity <= 100
        ensures 0 <= result && result <= 100000
        throws KeyNotFoundException
    {
        decimal price = await _prices.GetPrice(product);
        return price * quantity;
    }

    // ÉCHEC : la précondition et l'exception sont celles d'un appel ordinaire
    public async Task<decimal> TotalBad(int product)
    {
        return await _prices.GetPrice(product);           //! PreconditionMightNotHold, UndeclaredException
    }

    // OK : l'exception est traitée autour de l'await
    public async Task<decimal> PriceOrZero(int product)
        requires product > 0
        ensures 0 <= result
    {
        try
        {
            return await _prices.GetPrice(product);
        }
        catch (KeyNotFoundException)
        {
            return 0;
        }
    }

    // ÉCHEC : le stock a pu changer pendant l'attente
    public async Task Take(Stock stock)
        requires stock.Count > 0
        modifies stock
    {
        int capacity = stock.Capacity;
        await PriceOrZero(1);
        assert stock.Capacity == capacity;
        assert stock.Count > 0;                           //! AssertionMightNotHold
        if (stock.Count > 0)
            stock.Count--;
    }

    // ÉCHEC : hors périmètre v1, une tâche est attendue là où elle est créée
    public async Task Both(int product)
    {
        Task<decimal> first = PriceOrZero(1);             //! NotSupportedInVerifiedCode
        await first;
    }
}
