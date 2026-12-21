public closed record Signal
{
    /// <summary>Not enough data yet.</summary>
    /// <param name="MissingDays">How many days to wait before the first signal.</param>
    public sealed record NotReady(int MissingDays) : Signal;

    /// <summary>The price is above its limit.</summary>
    /// <param name="Distance">What the price must lose to come back to its limit.</param>
    public sealed record Above(int Distance) : Signal;

    public sealed record Normal : Signal;
}

/// <summary>A forgotten value: the documentation says what the components are.</summary>
public static class Trend
{
    /// <summary>The day of the first signal.</summary>
    public const int FirstDay = 26;

    public static pure Signal At(int day, int price, int limit)
        requires 0 <= day && 0 <= price && price <= 1_000_000 && 0 <= limit && limit <= 1_000_000
        ensures result is Signal.NotReady <==> day < FirstDay
        ensures day >= FirstDay ==> (result is Signal.Above <==> price > limit)
        => day < FirstDay ? new Signal.NotReady(FirstDay - day)
            : price > limit ? new Signal.Above(price - limit)
            : new Signal.Normal();
}
