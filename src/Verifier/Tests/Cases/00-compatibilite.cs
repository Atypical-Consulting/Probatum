// 00 — Compatibilité : tous les nouveaux mots-clés sont contextuels.
// Ce fichier est du C# existant valide. Il doit compiler sans aucun diagnostic,
// sauf le cas d'ambiguïté explicitement marqué.
// [NotVerified] : ce code n'est pas soumis à la preuve (lambdas libres, etc.),
// mais il est parsé avec la syntaxe étendue active. Le warning de masquage,
// émis au parsing, reste attendu.

[NotVerified]
public static class Compat
{
    public static int requires = 1;

    public static int ensures(int result) => result;

    public static void Locals()
    {
        int invariant = 2, decreases = 3, modifies = 4, reads = 5;
        int ghost = 6, pure = 7, lemma = 8, opaque = 9, owned = 10;
        int type = 11, closed = 12, sum = 13, count = 14, min = 15, max = 16;
        var old = new { Value = 1 };
        int forall = invariant + decreases + modifies + reads + ghost + pure
                   + lemma + opaque + owned + type + closed + sum + count
                   + min + max + old.Value;
        int exists = forall;
        _ = ensures(exists + requires);
    }

    // Une méthode existante nommée `assert` garde la priorité sur l'instruction.
    static void assert(bool b) { }

    public static void CallsExistingAssert()
    {
        assert(true);                                     //! warning ContractKeywordShadowed
    }

    // Les lambdas restent inchangées hors contrats.
    public static System.Func<int, int> Lambda() => x => x + 1;
}
