// 05 — terminaison : decreases

public static class Termination
{
    // OK : récursion simple
    public static pure int SumTo(int n)
        requires 0 <= n && n <= 1000
        decreases n
        ensures 2 * result == n * (n + 1)
        => n == 0 ? 0 : n + SumTo(n - 1);

    // OK : ordre lexicographique (Ackermann)
    public static pure integer Ack(integer m, integer n)
        requires m >= 0 && n >= 0
        decreases m, n
        ensures result >= 0
        => m == 0 ? n + 1
         : n == 0 ? Ack(m - 1, 1)
         : Ack(m - 1, Ack(m, n - 1));

    // OK : récursion mutuelle
    public static pure bool IsEven(int n)
        requires n >= 0
        decreases n
        => n == 0 || IsOdd(n - 1);

    public static pure bool IsOdd(int n)
        requires n >= 0
        decreases n
        => n != 0 && IsEven(n - 1);

    // ÉCHEC : la mesure ne décroît pas
    public static pure int Loop(int n)
        decreases n
        => n <= 0 ? 0 : Loop(n);                          //! TerminationMightFail

    // ÉCHEC : aucune mesure inférable (Collatz)
    public static void Collatz(integer n)
        requires n >= 1
    {
        while (n != 1)                                    //! TerminationMightFail
        {
            n = n % 2 == 0 ? n / 2 : 3 * n + 1;
        }
    }

    // OK : non-terminaison assumée explicitement
    public static void Server()
        decreases *
    {
        while (true)
            decreases *
        {
        }
    }

    // ÉCHEC : decreases * dans une boucle exige decreases * sur la méthode
    public static void ServerBad()
    {
        while (true)
            decreases *                                   //! DecreasesStarNotAllowed
        {
        }
    }
}
