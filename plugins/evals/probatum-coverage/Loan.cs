public closed record Answer
{
    /// <summary>The loan is accepted.</summary>
    /// <param name="Remaining">The amount that the client can still borrow after this loan. It is 0 when the loan reaches the ceiling.</param>
    public sealed record Accepted(int Remaining) : Answer;

    public sealed record Refused : Answer;
}

/// <summary>The code contradicts its documentation.</summary>
public static class Loan
{
    public static pure Answer Ask(int amount, int borrowed, int ceiling)
        requires 0 < amount && amount <= 1_000_000
        requires 0 <= borrowed && borrowed <= ceiling && ceiling <= 1_000_000
        ensures result is Answer.Accepted <==> borrowed + amount <= ceiling
        => borrowed + amount <= ceiling ? new Answer.Accepted(ceiling - borrowed) : new Answer.Refused();
}
