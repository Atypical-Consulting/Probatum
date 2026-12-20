// 18 — datatypes : hiérarchie fermée de records
// `closed` : aucune sous-classe hors de ce type. Les records positionnels sont
// immuables, donc acycliques : la récursion structurelle termine.

public closed abstract record Tree
{
    public sealed record Leaf : Tree;
    public sealed record Node(Tree Left, int Value, Tree Right) : Tree;
}

public static class Trees
{
    // OK : match exhaustif sans default, terminaison structurelle
    public static pure integer Size(Tree t)
        ensures result >= 0
        => t switch
        {
            Tree.Leaf => 0,
            Tree.Node(var l, _, var r) => Size(l) + 1 + Size(r),
        };

    // ÉCHEC : match non exhaustif
    public static pure int Root(Tree t)
        => t switch                                       //! MatchNotExhaustive
        {
            Tree.Node(_, var v, _) => v,
        };

    // OK : la précondition rend le match exhaustif
    public static pure int RootOk(Tree t)
        requires t is Tree.Node
        => t switch
        {
            Tree.Node(_, var v, _) => v,
        };

    // OK : prédicat récursif
    public static pure bool AllPositive(Tree t)
        => t switch
        {
            Tree.Leaf => true,
            Tree.Node(var l, var v, var r) => v > 0 && AllPositive(l) && AllPositive(r),
        };

    // ÉCHEC : récursion non structurelle
    public static pure int Weird(Tree t)
        => t switch
        {
            Tree.Leaf => 0,
            Tree.Node n => Weird(new Tree.Node(n.Left, n.Value, n.Right)),   //! TerminationMightFail
        };
}

// ÉCHEC : impossible d'étendre un type closed ailleurs
public sealed record Extra : Tree;                        //! ClosedTypeExtended
