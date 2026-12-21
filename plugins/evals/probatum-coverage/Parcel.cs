/// <summary>Nothing says what the second component is.</summary>
public static class Parcel
{
    /// <summary>The price of a parcel, in cents.</summary>
    public static (int Price, int Code) Quote(int grams)
        requires 0 < grams && grams <= 30_000
        ensures result.Price == 500 + 2 * grams
        => (500 + 2 * grams, grams > 2_000 ? 7 : 3);
}
