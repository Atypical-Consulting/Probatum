// 01 — requires / ensures / result / otherwise
// Convention : voir README.md. Sans marqueur //!, la méthode doit être prouvée.

public static class RequiresEnsures
{
    // OK : la précondition exclut le seul cas de débordement
    public static int Abs(int x)
        requires x != int.MinValue
        ensures result >= 0
        ensures result == x || result == -x
    {
        return x < 0 ? -x : x;
    }

    // ÉCHEC : postcondition fausse pour x == 0
    public static int Sign(int x)
        ensures result == 1 || result == -1               //! PostconditionMightNotHold
    {
        return x > 0 ? 1 : (x < 0 ? -1 : 0);
    }

    // OK : l'appelant établit la précondition et réutilise la postcondition (modularité)
    public static int UseAbs(int y)
        requires y > -100
        ensures result >= 0
    {
        return Abs(y);
    }

    // ÉCHEC : l'appelant ne garantit pas la précondition
    public static int UseAbsBad(int y)
    {
        return Abs(y);                                    //! PreconditionMightNotHold
    }

    // OK : corps d'expression après les clauses
    public static int Max(int a, int b)
        ensures result >= a && result >= b
        ensures result == a || result == b
        => a >= b ? a : b;

    // OK : désambiguïsation — `b =>` n'est pas une lambda, `=>` ouvre le corps
    public static int Pick(int a, int b)
        ensures result == b
        => b;

    // OK : clauses après les contraintes génériques
    public static T First<T>(T[] a) where T : notnull
        requires a.Length > 0
        => a[0];

    // OK : otherwise — précondition prouvée ET guard généré à l'exécution
    public static int Divide(int a, int b)
        requires b != 0 otherwise DivideByZeroException
        requires !(a == int.MinValue && b == -1) otherwise OverflowException
        ensures result == a / b
    {
        return a / b;
    }

    // ÉCHEC : otherwise exige un type d'exception
    public static void BadOtherwise(int x)
        requires x > 0 otherwise 42                       //! ContractSyntaxError
    { }

    // ÉCHEC : result dans une méthode void
    public static void NoResult()
        ensures result == 0                               //! ResultInVoidMethod
    { }

    // ÉCHEC : un paramètre nommé result rend la clause ambiguë
    public static int Shadow(int result)
        ensures result == 0                               //! ResultIsAmbiguous
        => 0;
}
