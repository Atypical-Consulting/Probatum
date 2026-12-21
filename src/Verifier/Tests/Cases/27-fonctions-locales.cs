// 27 — fonctions locales : chaque appel est remplacé par le corps de la fonction
// Rappel : une fonction locale n'a pas de contrat ; elle voit l'état exact de l'appel, avec ses variables capturées.
#nullable enable

public static class LocalFunctions
{
    // OK : la fonction lit et modifie une variable capturée
    public static int SumOfSquares(int a, int b)
        requires -100 <= a && a <= 100
        requires -100 <= b && b <= 100
        ensures result == a * a + b * b
    {
        int sum = 0;
        void Add(int x) => sum += x * x;
        Add(a);
        Add(b);
        return sum;
    }

    // ÉCHEC : la fonction change la variable à chaque appel
    public static void Counter()
    {
        int n = 0;
        int Next() => ++n;
        int first = Next();
        int second = Next();
        assert first == 1 && second == 2;
        assert first == second;                           //! AssertionMightNotHold
    }

    // ÉCHEC : l'erreur est signalée dans le corps, pour l'appel qui peut échouer
    public static int Scale(int x)
    {
        static int Triple(int y) => 3 * y;                //! OverflowPossible
        Triple(2);
        return Triple(x);
    }

    // OK : « return » ne quitte que la fonction
    public static int Clamp(int x, int low, int high)
        requires low <= high
        ensures low <= result && result <= high
        ensures low <= x && x <= high ==> result == x
    {
        return Bound();

        int Bound()
        {
            if (x < low)
                return low;
            if (x > high)
                return high;
            return x;
        }
    }

    // OK : une exception de la fonction est traitée autour de l'appel
    public static int ParseOr(int x, int other)
        ensures result == (x < 0 ? other : x)
    {
        void Check()
        {
            if (x < 0)
                throw new System.ArgumentException();
        }

        try
        {
            Check();
            return x;
        }
        catch (System.ArgumentException)
        {
            return other;
        }
    }

    // ÉCHEC : hors périmètre v1, une boucle avec un invariant convient mieux
    public static int Recursive(int n)
    {
        int Sum(int k) => k <= 0 ? 0 : Sum(k - 1);        //! NotSupportedInVerifiedCode
        return Sum(n);
    }

    // ÉCHEC : hors périmètre v1, la fonction n'est pas appelée directement
    public static void AsValue()
    {
        int One() => 1;
        System.Func<int> f = One;                         //! NotSupportedInVerifiedCode
    }
}
