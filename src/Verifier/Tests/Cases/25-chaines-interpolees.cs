// 25 — chaînes interpolées : résultat non null et opaque, trous évalués et prouvés
// Rappel : le texte dépend de la culture courante, donc rien n'en est connu, pas même d'une évaluation à l'autre.
#nullable enable

public enum Color { Red, Green }

public static class Interpolation
{
    // OK : le résultat n'est jamais null, quels que soient les trous
    public static string Describe(string? name, int count, long total, bool isOpen, char initial, decimal price)
        ensures result != null
        => $"{name} ({initial}) : {count} sur {total}, {isOpen}, {price}";

    // OK : le cas courant, un message d'exception
    public static decimal Withdraw(decimal balance, decimal amount)
        requires 0 <= amount
        ensures 0 <= result && result <= balance
        throws InvalidOperationException
    {
        if (amount > balance)
            throw new InvalidOperationException($"Solde insuffisant : {balance}, demandé : {amount}");

        return balance - amount;
    }

    // ÉCHEC : le texte est opaque
    public static string Text(int count)
        ensures result == "3"                             //! PostconditionMightNotHold
    {
        count = 3;
        return $"{count}";
    }

    // ÉCHEC : la longueur aussi
    public static string Length()
        ensures result.Length > 0                         //! PostconditionMightNotHold
    {
        int count = 3;
        return $"n = {count}";
    }

    // OK : sans trou variable, le compilateur calcule le texte
    public static string Constant()
        ensures result == "a b"
        => $"a {"b"}";

    // ÉCHEC : un trou est une expression comme une autre
    public static string Average(int total, int count) => $"{total / count}";   //! DivisionByZero, OverflowPossible

    // ÉCHEC
    public static string Next(int x) => $"{x + 1}";       //! OverflowPossible

    // ÉCHEC
    public static string First(string? s) => $"{s.Length}";   //! NullDereference

    // OK : les effets des trous ont lieu, de gauche à droite
    public static string Twice(int x)
        requires 0 <= x && x <= 100
    {
        int y = x;
        string text = $"{++y} {y += y}";
        assert y == 2 * x + 2;
        return text;
    }

    // ÉCHEC : ces trous appelleraient une méthode ToString inconnue
    public static string OfObject(object o) => $"{o}";    //! NotSupportedInVerifiedCode

    public static string OfEnum(Color c) => $"{c}";       //! NotSupportedInVerifiedCode

    public static string OfNullable(int? x) => $"{x}";    //! NotSupportedInVerifiedCode

    // ÉCHEC : ni format, ni alignement en v1
    public static string Format(decimal price) => $"{price:F2}";   //! NotSupportedInVerifiedCode

    public static string Alignment(int x) => $"{x,10}";   //! NotSupportedInVerifiedCode

    // ÉCHEC : une clause et un membre pur ont toujours la même valeur
    public static string Clause(int x)
        ensures result == $"{x}"                          //! NotSupportedInVerifiedCode
        => $"{x}";

    public static pure string Pure(int x) => $"{x}";      //! NotSupportedInVerifiedCode
}
