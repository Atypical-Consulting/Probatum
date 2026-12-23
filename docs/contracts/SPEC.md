# Contrats et preuve formelle pour C# — référence du langage

20 décembre 2026

## Introduction

Ce document décrit une extension de C# qui permet d’écrire des spécifications formelles dans le code et de les prouver à la compilation. L’objectif est la parité fonctionnelle avec Dafny, dans une syntaxe qui reste du C#.

Le compilateur est un fork de Roslyn. Les contrats sont parsés et liés comme du code C#, puis traduits vers un langage intermédiaire de vérification, et enfin envoyés au solveur SMT Z3, dans la version épinglée 5.5.0 : le compilateur refuse toute autre version. Un échec de preuve est un diagnostic de compilation, avec son contre-exemple.

Trois idées guident la conception :

- **Rester du C#** : les mots-clés sont contextuels, le code existant compile sans changement, et la syntaxe réutilise ce que C# connaît déjà (ranges `..`, collection expressions `[...]`, `with`, pattern matching).
- **Vérification modulaire** : chaque méthode est prouvée seule, contre les contrats des méthodes qu’elle appelle, jamais contre leur code.
- **Aucune trace à l’exécution par défaut** : contrats et code ghost sont effacés à la compilation. Seuls les guards `otherwise` restent.

Statut : spécification v1, décisions arrêtées (voir Décisions de conception). Chaque feature a son fichier de test dans la suite `src/Verifier/Tests/Cases` (numéro indiqué dans chaque section).

## Principes sémantiques globaux

Ces règles s’appliquent à toutes les features décrites ensuite.

### Placement des clauses

Les clauses de contrat se placent après la signature et après les éventuelles contraintes `where`, avant le corps `{ … }` ou `=> …`. Elles ne prennent pas de point-virgule, sauf pour un membre sans corps (interface, `contracts for`).

```csharp
public static T First<T>(T[] a) where T : notnull
    requires a.Length > 0
    => a[0];
```

### Ordre et bonne formation

Les clauses sont lues dans l’ordre. Chacune doit être **bien formée** : pas d’index hors bornes, pas de division par zéro, pas d’appel dont la précondition est fausse. Pour le prouver, une clause peut s’appuyer sur les clauses qui la précèdent.

```csharp
ensures -1 <= result && result < a.Length
ensures result >= 0 ==> a[result] == x   // a[result] est sûr grâce à la ligne précédente
```

### Code compilé et code ghost

Tout ce qui sert uniquement à la preuve est **ghost** : contrats, variables et méthodes `ghost`, lemmes, types mathématiques. Le code ghost est effacé à la compilation et ne peut jamais influencer le code compilé.

### Arithmétique

- Dans les contrats et le code ghost, l’arithmétique est **mathématique** : `a + b` ne déborde jamais. Une variable ou un champ `ghost int` n’est donc pas borné. En revanche, une valeur ghost donnée à un paramètre, ou retournée, doit tenir dans le type déclaré (`OverflowPossible`).
- Dans le code compilé, tout débordement doit être **prouvé impossible**, sauf dans `unchecked(…)`, modélisé exactement en modulo 2³².
- `/` et `%` suivent la troncature vers zéro de C#, partout.

### Modularité

Un appel `M(x)` est vérifié ainsi : prouver la précondition de `M`, oublier tout ce que `M` a le droit de modifier (`modifies`), puis supposer sa postcondition. Le corps de `M` n’est jamais consulté, sauf pour les fonctions pures, qui peuvent être dépliées (2 niveaux par défaut).

## Contrats de méthode

Tests : `01-requires-ensures.cs`.

### requires

Une précondition est une obligation de l’**appelant**. Dans le corps, elle est supposée vraie ; à chaque site d’appel, elle doit être prouvée. Une méthode peut avoir plusieurs `requires`, combinés par conjonction.

### ensures et result

Une postcondition est une obligation de la **méthode** : elle doit être vraie à chaque `return`. Dans un `ensures`, le mot-clé `result` désigne la valeur retournée.

```csharp
public static int Abs(int x)
    requires x != int.MinValue
    ensures result >= 0
    ensures result == x || result == -x
{
    return x < 0 ? -x : x;
}
```

Règles :

- `result` dans une méthode `void` est une erreur (`ResultInVoidMethod`).
- Un paramètre nommé `result` rend la clause ambiguë et est une erreur (`ResultIsAmbiguous`).

### otherwise

`requires P otherwise E` fait deux choses : la précondition reste à prouver chez l’appelant, et le compilateur génère en plus un guard à l’exécution qui lève `E` si `P` est faux. C’est utile pour les API publiques appelées par du code non vérifié.

```csharp
public static int Divide(int a, int b)
    requires b != 0 otherwise DivideByZeroException
    requires !(a == int.MinValue && b == -1) otherwise OverflowException
    ensures result == a / b
{
    return a / b;
}
```

`otherwise` doit être suivi d’un type d’exception (`ContractSyntaxError` sinon). Il ne dispense jamais de prouver la précondition dans du code vérifié.

Le guard est du code compilé, exécuté avant le corps du membre (après l’appel `base(…)` ou `this(…)` dans un constructeur) :

- sa condition ne peut pas utiliser d’état ghost (`GhostInCompiledCode`), son arithmétique est celle de la machine (`OverflowPossible`), et elle ne déclare pas de variable ;
- l’exception est un type non abstrait qui a un constructeur accessible sans paramètre ;
- seules les clauses du membre lui-même génèrent un guard : un membre d’interface ou abstrait n’a pas de corps, et un override n’exécute pas les guards de sa base.

### Corps d’expression

Après les clauses, `=>` ouvre le corps d’expression. Dans une clause, `identifiant =>` n’est jamais une lambda : voir la section sur la désambiguïsation.

## États passés : old et old@label

Tests : `02-old-labels.cs`.

`old(e)` évalue `e` dans l’état du tas à l’entrée de la méthode. Il n’est valide que dans un contexte à deux états : `ensures`, corps de méthode, invariants de boucle. Dans un `requires`, c’est une erreur (`OldNotAllowedHere`).

```csharp
public void Increment()
    requires Value < int.MaxValue
    modifies this
    ensures Value == old(Value) + 1
{
    Value++;
}
```

Sur un tableau, `old(a[i])` désigne le contenu de la case à l’entrée, pas la référence.

### old@label

`old@L(e)` évalue `e` dans l’état du programme au label C# `L:`. Un label inconnu est une erreur (`UnknownLabel`).

```csharp
{
    Value++;
mid:
    Value += 2;
    assert Value == old@mid(Value) + 2;
}
```

## Instructions de preuve : assert et assume

Tests : `03-assert-assume.cs`.

- `assert P;` demande au vérificateur de prouver `P` à ce point. Une fois prouvé, `P` est supposé pour la suite : un `assert` sert aussi de point d’appui à une preuve difficile.
- `assume P;` admet `P` sans preuve. C’est une porte ouverte à l’incohérence (`assume false;` rend tout prouvable). Chaque `assume` produit donc un avertissement (`AssumeStatement`), et il doit rester rare.

```csharp
public static int Stepwise(int x)
    requires 0 <= x && x <= 10
    ensures result <= 100
{
    int y = x * x;
    assert y <= 100;
    return y;
}
```

Les deux instructions sont ghost : effacées à la compilation, sans aucun coût à l’exécution.

## Boucles

Tests : `04-invariants-boucle.cs`.

Les clauses de boucle se placent entre l’en-tête (`while (…)` ou `for (…)`) et le corps. Il y en a trois :

- `invariant P` : vrai avant chaque test de la condition ;
- `decreases e` : mesure de terminaison (section suivante), inférée dans les cas simples comme `n - i` ;
- `modifies S` : ce que la boucle a le droit de modifier. Par défaut, c’est le `modifies` de la méthode.

```csharp
for (int i = 0; i < a.Length; i++)
    invariant 0 <= i && i <= a.Length
    invariant forall k in 0..i => a[k] != x
{
    if (a[i] == x) return i;
}
```

La boucle est vérifiée en trois étapes, sans jamais la dérouler :

1. L’invariant doit être vrai à l’entrée (`InvariantMightNotHoldOnEntry`).
2. Partant d’un état arbitraire où l’invariant et la condition sont vrais, une itération doit le préserver (`InvariantMightNotBeMaintained`).
3. Après la boucle, seuls l’invariant et la négation de la condition sont connus.

Conséquence pratique : un invariant trop faible ne fait pas échouer la boucle, mais la postcondition qui en dépend (`PostconditionMightNotHold`). C’est l’erreur la plus fréquente.

Le `modifies` de boucle compte quand une méthode modifie une partie de son cadre seulement : sans lui, la boucle « oublie » le contenu de tout ce que la méthode peut modifier (exemple dans la section Dynamic frames).

### foreach

`foreach` est accepté sur toute collection qui expose un modèle `seq` : un tableau ou un span (`a[..]`), ou un type muni d’une propriété ghost `Model` via `contracts for` (par exemple `List<T>`). La clause `ghost index i` déclare le nombre d’itérations déjà faites, utilisable dans les invariants.

```csharp
foreach (var x in a)
    ghost index i
    invariant s == sum k in 0..i => a[k]
{
    s += x;
}
```

Dans le corps, `x == Model[i]` est connu. Modifier la collection pendant l’itération est interdit (`CollectionModifiedDuringIteration`). Après la boucle, `i == Model.Length` est connu. La terminaison est automatique. Tests : `23-foreach.cs`.

## Terminaison

Tests : `05-terminaison.cs`.

Toute boucle et toute récursion doivent terminer, par défaut. La preuve repose sur une **mesure** `decreases e` : une valeur bornée inférieurement (entier ≥ 0, ou taille d’un datatype) qui décroît strictement à chaque itération ou appel récursif.

```csharp
public static pure int SumTo(int n)
    requires 0 <= n && n <= 1000
    decreases n
    ensures 2 * result == n * (n + 1)
    => n == 0 ? 0 : n + SumTo(n - 1);
```

- **Inférence** : pour les cas simples (`i < n` avec `i++`, paramètre décrémenté), la mesure est inférée et la clause peut être omise.
- **Ordre lexicographique** : `decreases m, n` décroît si `m` décroît, ou si `m` est inchangé et `n` décroît. C’est ce qui prouve Ackermann.
- **Récursion mutuelle** : les méthodes qui s’appellent mutuellement forment un groupe ; la mesure doit décroître à chaque appel à l’intérieur du groupe.
- **`decreases *`** : renonce à prouver la terminaison (serveur, boucle d’événements). Une boucle `decreases *` n’est permise que dans une méthode elle-même déclarée `decreases *` (`DecreasesStarNotAllowed` sinon), et une telle méthode ne peut pas être appelée depuis du code qui doit terminer.

Une fonction `pure` doit toujours terminer : `decreases *` y est interdit.

## Expressions de spécification

Tests : `06-quantificateurs.cs`.

### Nouveaux opérateurs

| Opérateur | Sens | Priorité | Où |
| --- | --- | --- | --- |
| `A ==> B` | implication (si A alors B) | la plus basse, associatif à droite | contrats, ghost |
| `A <==> B` | équivalence | juste au-dessus de `==>` | contrats, ghost |
| `x in S` | appartenance à une seq, un set, un multiset ou aux clés d’une map | comme `==` | contrats, ghost |

Ainsi, `k != i && k != j ==> a[k] == old(a[k])` se lit « si k est différent de i et de j, alors… ».

### Quantificateurs

```csharp
forall k in 0..a.Length => a[k] <= result                // borné
exists k in 0..a.Length => a[k] == result
forall i in 0..n, j in 0..n => i < j ==> a[i] <= a[j]    // plusieurs variables
forall x in s => x > 0                                   // sur une collection ghost
forall integer x => Twice(x) - x == x                    // non borné, typé
```

- Les plages `a..b` sont **semi-ouvertes**, comme les ranges C# : `0..n` couvre 0 à n − 1.
- Dans la plage d’un quantificateur, `..` a la priorité la plus basse : `0..n + 1` signifie `0..(n + 1)`. En C#, la même écriture signifie `(0..n) + 1`, qui n’a pas de sens ; partout ailleurs (par exemple `a[..n]`), la priorité de C# s’applique.
- Entre deux valeurs d’un même paramètre de type `T`, `==` et `!=` sont permis en contexte ghost : c’est l’égalité mathématique.
- Le corps après `=>` s’étend aussi loin que possible.
- Un quantificateur **borné** est compilable (traduit en boucle) et peut figurer dans le corps d’une fonction `pure`. Un quantificateur non borné est ghost uniquement (`QuantifierNotCompilable`).

### Triggers

Le solveur instancie un `forall` quand il rencontre un terme qui correspond à son **trigger**. Le vérificateur choisit les triggers automatiquement ; on peut les imposer entre crochets :

```csharp
assert forall integer x [trigger Twice(x)] => Twice(x) - x == x;
```

Si aucun trigger n’est possible (arithmétique pure), le vérificateur émet `NoTriggerFound`, en avertissement : la preuve peut devenir lente ou instable.

### Bonne formation

Le corps d’un quantificateur doit être bien formé pour toute valeur de la plage : `forall k in 0..a.Length + 1 => a[k] >= 0` est rejeté (`IndexOutOfRange`).

## Compréhensions : sum, count, min, max

Tests : `07-comprehensions.cs`.

Les compréhensions calculent une valeur sur une plage, avec la même forme que les quantificateurs :

| Forme | Résultat | Type |
| --- | --- | --- |
| `sum k in 0..n => e` | somme des `e` | `integer` (jamais de débordement) |
| `count k in 0..n => P` | nombre de `k` pour lesquels `P` est vrai | `integer` |
| `min k in 0..n => e` | plus petite valeur de `e` | type de `e` |
| `max k in 0..n => e` | plus grande valeur de `e` | type de `e` |

```csharp
public static integer Sum(int[] a)
    ensures result == sum k in 0..a.Length => a[k]
{
    integer s = 0;
    for (int i = 0; i < a.Length; i++)
        invariant 0 <= i && i <= a.Length
        invariant s == sum k in 0..i => a[k]
    {
        s += a[i];
    }
    return s;
}
```

- `sum` et `count` valent 0 sur une plage vide.
- `min` et `max` exigent une plage non vide, à prouver (`EmptyRangeInMinMax`).
- Le vérificateur fournit les axiomes de découpage, par exemple « la somme sur `0..i+1` est la somme sur `0..i` plus le terme `i` », pour que l’invariant ci-dessus se prouve sans lemme.

## Pureté : pure, reads, opaque

Tests : `08-purete.cs`.

### pure

Le modificateur `pure` déclare une méthode ou une propriété **sans effet**. C’est la seule sorte de méthode appelable dans un contrat (`ImpureCallInContract` sinon). Une méthode pure doit :

- ne rien écrire dans le tas (`WriteInPureMethod`) ;
- être **totale** : terminer et ne jamais lever d’exception, ce qui oblige à prouver ses index, divisions et déréférencements ;
- déclarer ce qu’elle lit avec `reads` (`ReadsViolation` sinon). Un membre pur d’instance lit `this` implicitement.

```csharp
public static pure int Square(int x)
    requires -46340 <= x && x <= 46340
    => x * x;

public pure int Count => count;
```

Une fonction pure est connue du vérificateur par son contrat **et** par son corps, déplié jusqu’à 2 niveaux (fuel = 2).

### opaque et reveal

Une fonction `opaque pure` n’est connue que par son contrat. Son corps n’est visible qu’après `reveal F;`, dans la portée courante. C’est l’outil pour garder des preuves rapides et stables quand une définition est grosse.

```csharp
public static opaque pure int Secret(int x)
    requires 0 <= x && x <= 1000
    => x + 1;

public static void UseSecret()
{
    reveal Secret;
    assert Secret(1) == 2;
}
```

## Code ghost et types mathématiques

Tests : `09-ghost.cs`.

### ghost

`ghost` s’applique aux variables locales, aux champs et aux méthodes. Le code ghost sert à la preuve et disparaît à la compilation. Une valeur ghost ne peut jamais influencer une valeur compilée (`GhostInCompiledCode`). Une fonction `pure` dont le corps lit de l’état ghost est elle-même ghost, sans avoir à le déclarer.

```csharp
int i = 0;
ghost integer steps = 0;
while (i < n)
    invariant 0 <= i && i <= n
    invariant steps == i
{
    i++;
    steps = steps + 1;
}
```

### Types mathématiques

| Type | Valeur | Opérations |
| --- | --- | --- |
| `integer` | entier non borné (compilé en `BigInteger`) | arithmétique sans débordement |
| `seq<T>` | séquence immuable | `s.Length`, `s[i]`, `s[i..j]`, `s + t`, `x in s` |
| `set<T>` | ensemble fini | `+` union, `*` intersection, `-` différence, `<=` inclusion, `x in s` |
| `multiset<T>` | ensemble avec multiplicités | `m[x]` multiplicité, `m.Count`, mêmes opérateurs que `set` |
| `map<K,V>` | table finie | `m[k]`, `k in m`, `m with { [k] = v }` |

Les valeurs littérales utilisent les collection expressions de C#, typées par la cible : `ghost set<int> a = [1, 2, 3];`. Tout accès est vérifié : index de `seq` dans les bornes (`IndexOutOfRange`), clé présente dans une `map` (`KeyNotInMap`).

### Du code vers les modèles

- `a[..]` sur un tableau donne, en contexte ghost, la `seq` de son contenu. `a[..n]` donne les n premiers éléments.
- `multiset(s)` convertit une séquence en multiset. C’est la manière standard de dire « même contenu, ordre différent » :

```csharp
ensures multiset(a[..]) == old(multiset(a[..]))
```

## Lemmes et preuves explicites

Tests : `10-lemmes.cs`.

Quand le solveur ne trouve pas une preuve seul, on la lui donne avec quatre outils, tous ghost.

### lemma

Un lemme est une méthode ghost dont le contrat est un théorème : `requires` sont les hypothèses, `ensures` la conclusion, et le corps est la preuve. L’appeler revient à utiliser le théorème. La preuve par induction s’écrit comme un appel récursif.

```csharp
public static lemma void SumFormula(integer n)
    requires n >= 0
    decreases n
    ensures 2 * Sum(n) == n * (n + 1)
{
    if (n > 0) SumFormula(n - 1);   // hypothèse d'induction
}
```

Un lemme ne peut pas modifier le tas (`WriteInGhostContext`).

### calc

`calc` enchaîne des égalités (ou inégalités) vérifiées une à une. Une indication entre accolades justifie une étape. Une étape fausse produit `CalcStepMightNotHold`.

```csharp
calc {
    2 * Sum(n + 1);
    == 2 * (n + 1 + Sum(n));
    == 2 * (n + 1) + 2 * Sum(n);
    == { SumFormula(n); }
       2 * (n + 1) + n * (n + 1);
    == (n + 1) * (n + 2);
}
```

### assert … by

`assert P by { … }` prouve `P` avec l’aide du bloc, sans que le contenu du bloc soit visible ensuite. Cela limite ce que le solveur doit considérer dans la suite de la preuve.

```csharp
assert Sum(10) == 55 by { SumFormula(10); }
```

### Instruction forall

L’instruction `forall` applique un raisonnement à toute une plage et produit le `forall` correspondant :

```csharp
forall k in 0..n + 1 ensures 2 * Sum(k) == k * (k + 1)
{
    SumFormula(k);
}
```

## Tas : modifies, reads, fresh, unchanged

Tests : `11-tas-frames.cs`.

Le vérificateur ne connaît d’une méthode appelée que son contrat. Il doit donc savoir ce qu’elle peut toucher : c’est son **cadre** (frame).

| Clause | Sens | Diagnostic |
| --- | --- | --- |
| `modifies S` | la méthode peut écrire dans les objets de `S` ; tout le reste est inchangé | `ModifiesViolation` |
| `reads S` | une fonction pure ne lit que les objets de `S` | `ReadsViolation` |
| `fresh(e)` | `e` (objet ou ensemble d’objets) a été alloué pendant l’appel | — |
| `unchanged(e)` | les champs de `e` n’ont pas changé depuis l’entrée | — |

`S` peut être un objet (`this`, `c`, un tableau `a`), un span, une liste d’objets, ou une expression ghost de type `set<object>`. Un span ne désigne que ses éléments, et non le tableau entier (voir « Spans »). Une méthode sans `modifies` ne modifie rien d’existant.

```csharp
public static void Preserve(Cell c, Cell d)
    requires c != d
    modifies c
    ensures d.Value == old(d.Value)
{
    Set(c, 5);   // Set ne modifie que c, donc d est intact
}
```

Sans `requires c != d`, la même postcondition échoue : `d` peut être un **alias** de `c`. C’est le cœur du raisonnement sur le tas.

### Objets frais

Un objet alloué pendant la méthode (par `new` ou par un appel qui garantit `fresh(result)`) n’est l’alias d’aucun objet préexistant. La méthode peut l’écrire librement, sans `modifies`.

## Méthodologie A : invariants de classe et ownership

Tests : `12-invariants-classe.cs`. Approche inspirée de Spec#.

Cette méthodologie est du **sucre syntaxique** sur la méthodologie B : le vérificateur n’a qu’un seul encodage du tas, les dynamic frames. Le désucrage est le suivant :

| Écrit | Généré |
| --- | --- |
| `invariant P;` | un conjoint `P` dans un prédicat ghost `Valid()` |
| champ `owned` | l’objet et son `Repr` ajoutés au `Repr` ghost de `this` |
| méthode publique d’instance | `requires Valid()` et `ensures Valid()` implicites |
| constructeur | `ensures Valid() && fresh(Repr)` implicite |
| `modifies this` | `modifies Repr` |

Les méthodes privées n’héritent pas de `Valid()` : elles déclarent ce dont elles ont besoin.

### invariant de classe

Un membre `invariant P;` déclare une propriété vraie pour tout objet de la classe, vue de l’extérieur.

```csharp
public class BoundedStack
{
    private readonly owned int[] items;
    private int count;

    invariant 0 <= count && count <= items.Length;
    …
}
```

Les règles de vérification :

- le constructeur doit établir l’invariant ;
- chaque méthode publique peut le supposer à l’entrée et doit le rétablir à la sortie (`InvariantMightNotHoldOnExit`, signalé sur la signature) ;
- pendant une méthode, l’invariant est **suspendu** : il peut être temporairement faux ;
- un appel public sur `this` pendant que l’invariant est rompu est interdit (`InvariantMightNotHoldAtCall`). C’est ce qui protège contre la réentrance.
- l’invariant peut appeler des fonctions `pure` privées ou statiques. Un membre `pure` public d’instance suppose `Valid()` : l’appeler depuis l’invariant est circulaire et échoue (`InvariantMightNotHoldAtCall`).

### owned

Un champ `owned` désigne un objet qui appartient à `this` : sa représentation interne.

- `modifies this` couvre aussi les objets possédés ;
- l’invariant peut parler de leur contenu ;
- un objet possédé ne doit pas s’échapper, par exemple en étant retourné ou stocké ailleurs (`OwnedObjectEscapes`).

L’avantage de cette méthodologie est la concision : le client n’écrit que des contrats sur les propriétés publiques. Sa limite est la rigidité : les structures partagées ou cycliques (graphes, listes doublement chaînées) s’y expriment mal.

## Méthodologie B : dynamic frames

Tests : `13-dynamic-frames.cs`. Approche inspirée de Dafny.

Rien n’est implicite : la classe expose trois éléments ghost que ses contrats manipulent explicitement.

| Élément | Rôle |
| --- | --- |
| `ghost set<object> Repr` | les objets qui composent la structure (son cadre) |
| `pure bool Valid()` | l’invariant, sous forme de prédicat |
| `ghost seq<int> Model` | la fonction d’abstraction : ce que la structure représente |

```csharp
public pure bool Valid()
    reads this, Repr
    => this in Repr && data in Repr
       && 0 <= size && size <= data.Length
       && Model == data[..size];

public void Add(int x)
    requires Valid() && Model.Length < 1_000_000
    modifies Repr
    ensures Valid() && fresh(Repr - old(Repr))
    ensures Model == old(Model) + [x]
{ … }
```

Le motif complet :

- chaque méthode publique demande `Valid()` et le rétablit ;
- `modifies Repr` dit « je ne touche que ma représentation » ;
- `fresh(Repr - old(Repr))` garantit que les objets ajoutés au cadre sont neufs, donc non partagés avec le client ;
- le client ne raisonne que sur `Model` : `assert l.Model == [1, 2];`.

Dans le corps de `Add`, la boucle de recopie déclare `modifies bigger`. Sans cette clause, elle hériterait du `modifies Repr` de la méthode et oublierait le contenu de `data`, ce qui ferait échouer `Valid()`.

L’avantage est la flexibilité : structures partagées, cycliques, itérateurs. La contrepartie est la verbosité, que du sucre syntaxique pourrait réduire (par exemple un attribut qui génère `Repr` et `Valid()`).

## Exceptions

Tests : `14-exceptions.cs`.

Une méthode ne peut lever que les exceptions qu’elle **déclare**. Deux clauses déclarent une exception :

- `requires P otherwise E` : `E` est levée par le guard généré (section Contrats de méthode) ;
- `throws E ensures Q` : la méthode peut lever `E`, et quand elle le fait, `Q` est vrai.

```csharp
public void Withdraw(int amount)
    requires amount > 0 otherwise ArgumentOutOfRangeException
    modifies this
    ensures Balance == old(Balance) - amount
    throws InvalidOperationException ensures Balance == old(Balance)
{
    if (amount > Balance) throw new InvalidOperationException();
    Balance -= amount;
}
```

- `ensures` sans `throws` s’applique uniquement au retour normal.
- `throws E ensures Q` s’applique à `E` et à ses sous-classes. `throws E` seul est permis (aucune garantie sur l’état).
- Une méthode publique d’instance doit rétablir l’invariant de classe avant de lever (`InvariantMightNotHoldOnExit`). Comme dans un `ensures`, `Q` peut donc le supposer et appeler les membres `pure` publics de `this`.
- Lever ou laisser se propager une exception non déclarée est une erreur (`UndeclaredException`), y compris quand elle vient d’un appel.
- Une postcondition exceptionnelle fausse produit `ExceptionalPostconditionMightNotHold`.
- Dans un `try`/`catch`, le bloc `catch (E)` peut supposer la postcondition exceptionnelle de l’appel qui l’a levée.

Les erreurs de programmation (`IndexOutOfRangeException`, `NullReferenceException`, `DivideByZeroException`, débordements) ne se déclarent pas : elles doivent être prouvées impossibles.

## Nullabilité

Tests : `15-nullabilite.cs`.

Avec `#nullable enable`, les nullable reference types de C# deviennent des **garanties prouvées**. Les avertissements du compilateur standard deviennent des erreurs de preuve, et les trous connus des NRT sont fermés.

| Situation | C# standard | Ici |
| --- | --- | --- |
| déréférencement d’un `string?` non testé | avertissement | erreur `NullDereference` |
| `s!` | accepté sans vérification | `s != null` doit être prouvé (`NullForgivingUnproven`) |
| `null!` | accepté | erreur `NullForgivingUnproven` |
| `new string[3]` | accepté, éléments null | erreur `NonNullArrayNotInitialized` |
| champ non-nullable non initialisé par le constructeur | avertissement | erreur `NonNullFieldNotInitialized` |

Les types non-nullables dispensent d’écrire `requires a != null` partout. Un `T?` se combine naturellement avec les contrats :

```csharp
public static int LenOrZero(string? s)
    ensures s == null ==> result == 0
    => s == null ? 0 : s.Length;
```

### Paramètres de type

Tests : `Soundness/generic-dereference.cs`.

Le corps d’une méthode générique ne connaît pas l’argument de type, et un argument `string?` peut être `null`. Le déréférencement d’une valeur d’un paramètre de type `T` (appel de méthode, propriété, champ ou indexeur atteint par une contrainte) n’est donc accepté que si les contraintes de `T` excluent `null` : `notnull`, `struct`, `unmanaged`, `class` sans `?`, ou une classe de base ou une interface non annotée. Sinon, il est refusé (`NotSupportedInVerifiedCode`). La valeur déréférencée doit alors être prouvée non nulle (`NullDereference`) : un paramètre `T` l’est, un paramètre `[AllowNull] T` ou une valeur `T?` ne le sont pas.

C# ne fait qu’avertir quand un argument de type qui peut être `null` (`string?`, `int?`, ou un paramètre de type que ses contraintes n’en empêchent pas) prend la place d’un paramètre de type dont les contraintes l’excluent. Un tel argument est refusé à l’appel, pour la méthode comme pour ses types englobants (`NotSupportedInVerifiedCode`).

Les membres d’un type générique sont vérifiés une fois, pour un `T` dont les champs ont les faits. Une vue d’un objet par une autre construction du même type, qui ne diffère que par la nullabilité d’un argument de type, laisserait une écriture briser ces faits : par une vue `Cell<string?>` d’un `Cell<string>`, `c.Value = null` n’a rien à prouver. C# ne fait qu’avertir (CS8619, CS8620). Une conversion qui n’existe en C# que si l’on ignore la nullabilité des arguments de type (vers une autre construction du même type, ou vers une interface ou une classe de base construite autrement, comme `Cell<string>` vers `IStore<string?>`) est refusée (`NotSupportedInVerifiedCode`), où que la valeur aille : argument, y compris `ref`, `out` et le receveur d’une méthode d’extension, affectation, déconstruction, retour, conversion explicite, variable d’un `foreach`, branche d’une expression conditionnelle, d’un `switch` ou d’un `??`, et composante d’un tuple (tests : `Soundness/generic-variance.cs`). La covariance d’un paramètre de type `out` (`ISupply<string>` vers `ISupply<string?>`), que C# accepte sans avertir, reste acceptée : elle ne permet pas d’écrire.

```csharp
public static string Show<T>(T x) where T : notnull => x.ToString() ?? "";

Show("a");             // prouvé
Show<string?>(null);   // NotSupportedInVerifiedCode
```

### Attributs de flux

Tests : `Soundness/nullable-flow-attributes.cs`, `Soundness/nullable-implementations.cs`.

Trois attributs de `System.Diagnostics.CodeAnalysis` relâchent le type non-nullable d’un paramètre ou d’un résultat, pour `string` comme pour `T`. Ce que le membre peut laisser à `null`, l’appelant ne le suppose jamais non nul :

| Attribut | Où | Le membre | L’appelant |
| --- | --- | --- | --- |
| `[AllowNull]` | paramètre, sauf `out` | peut recevoir `null` : rien n’est supposé à l’entrée | peut passer `null` |
| `[MaybeNull]` | paramètre `ref` ou `out`, résultat | peut rendre `null` | ne sait pas que la valeur est non nulle |
| `[MaybeNullWhen(b)]` | paramètre `ref` ou `out` d’un membre qui rend un `bool` | peut rendre `null` quand le résultat vaut `b`, et prouve la valeur non nulle sinon (`PostconditionMightNotHold`, sur le paramètre) | sait la valeur non nulle quand le résultat ne vaut pas `b` |

```csharp
public static bool TryGet<T>([MaybeNullWhen(false)] out T value)
{
    value = default!;
    return false;
}
```

- Dans le corps, un paramètre ainsi marqué admet `null`. Ce qu’un paramètre `ref` ou `out` rend est vérifié au retour : un `[AllowNull] ref string` rend une valeur non nulle.
- Le `!` d’une valeur affectée à un tel paramètre, ou rendue par un membre `[MaybeNull]`, n’a rien à prouver : l’emplacement admet `null`, et rien n’est supposé de la valeur. Partout ailleurs, `default!` et `null!` restent refusés.
- Une variable dont le type exclut `null` ne reçoit pas une valeur qui peut l’être (`NullForgivingUnproven`). `out var` et `var` prennent le type déclaré du membre : écrire `out string? s` ou `out T? v`.
- Une redéfinition ou une implémentation reçoit `null` dès qu’un des membres qu’elle remplace l’admet, et ne rend `null` que là où tous l’admettent, car leurs appelants supposent ce qu’ils disent.
- Il en va de même de l’annotation `?` du résultat et des paramètres, que C# ne fait que comparer avec un avertissement (CS8764 à CS8767). Le résultat d’une redéfinition ou d’une implémentation exclut `null` dès qu’un des membres qu’elle remplace l’exclut : `string? Name() => null`, qui implémente `string Name()`, est refusé au retour (`NullForgivingUnproven`), de même que la valeur d’une tâche (`Task<string?>` pour `Task<string>`). Un paramètre reçoit `null` dès qu’un de ces membres l’admet : dans `void Take(string s)`, qui implémente `void Take(string? s)`, `s` admet `null`, comme un `[AllowNull] string s` (`NullDereference` sur `s.Length`). Seule l’annotation de premier niveau est lue, celle d’un `T?` comprise, et pas celle des arguments de type (`List<string?>`).
- `[MaybeNullWhen]` sur un membre qui ne rend pas un `bool`, `[MaybeNull]` sur un paramètre par valeur et `[AllowNull]` sur un `out` sont sans effet. `NotNull`, `NotNullWhen`, `NotNullIfNotNull`, `MemberNotNull` et `DisallowNull` ne sont pas lus : ils ne relâchent rien.

Pour créer un tableau d’éléments non-nullables, deux formes sont acceptées : une collection expression (`["a", "b"]`), ou l’intrinsèque `Arrays.Create<T>(int length, pure Func<int, T> init)`, qui garantit `result[i] == init(i)` pour tout `i`. Sinon, il faut un `string?[]`.

### Types valeur nullables

Tests : `26-nullables.cs`.

Un `T?` de type valeur vaut `null` ou contient une valeur. Un opérateur arithmétique donne `null` dès qu’un opérande est `null`, et rien n’est alors calculé : ses obligations (débordement, diviseur nul) ne portent que sur le cas où les deux valeurs existent. Une comparaison `<`, `<=`, `>`, `>=` avec `null` est fausse. `&` et `|` sur `bool?` suivent la logique à trois valeurs de C#.

```csharp
public static decimal? Discount(decimal price, decimal? rate)
    requires 0 <= price
    requires rate != null ==> 0 <= rate && rate <= 1
    ensures rate != null ==> 0 <= result && result <= price
    => price * rate;
```

- `x ??= e` n’évalue `e` que si `x` est `null` ;
- une conversion porte sur le contenu : `(byte?)x` a les mêmes obligations que `(byte)x`, que `x` soit nullable ou non (`OverflowPossible`) ;
- `n.GetValueOrDefault()` vaut `n ?? default`, et `n.GetValueOrDefault(d)` vaut `n ?? d` (`d` est toujours évalué) ;
- un motif constant ou relationnel ne reconnaît que le contenu : `n is 3` et `n is > 0` sont faux quand `n` est null ;
- un opérateur défini par l’utilisateur n’est pas supporté sur des valeurs nullables (`NotSupportedInVerifiedCode`).

## Fonctions locales

Tests : `27-fonctions-locales.cs`.

Une fonction locale n’a pas de contrat. Le vérificateur remplace chaque appel par le corps de la fonction, dans l’état de l’appel : l’effet sur les variables capturées et sur les champs est donc connu exactement, et les vérifications du corps sont refaites pour chaque appel.

```csharp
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
```

- `old(e)`, dans le corps, est la valeur à l’entrée du membre. Pour un paramètre de la fonction, c’est la valeur reçue ;
- une fonction qui n’est jamais appelée ne s’exécute pas : son corps n’est pas vérifié ;
- une fonction locale n’est pas `pure` : un contrat, du code `ghost` ou un membre `pure` ne l’appelle pas (`ImpureCallInContract`, `WriteInGhostContext`) ;
- une fonction récursive, générique, asynchrone, qui est un itérateur, qui a un paramètre par référence, ou qui est convertie en délégué n’est pas supportée (`NotSupportedInVerifiedCode`). Il en va de même au-delà de 256 appels remplacés dans un membre.

## async et await

Tests : `28-async.cs`.

Le contrat d’une méthode qui retourne `Task`, `Task<T>`, `ValueTask` ou `ValueTask<T>` décrit la **fin de la tâche** : `result` est la valeur que donne `await`, de type `T`, les `ensures` valent quand la tâche se termine, et un `throws` est une exception que l’`await` propage.

```csharp
public interface IPrices
{
    Task<decimal> GetPrice(int product)
        requires product > 0
        ensures 0 <= result && result <= 1000;
}

public async Task<decimal> Total(int product, int quantity)
    requires product > 0 && 0 <= quantity && quantity <= 100
    ensures 0 <= result && result <= 100000
{
    decimal price = await _prices.GetPrice(product);
    return price * quantity;
}
```

Pendant un `await`, un autre code peut s’exécuter et modifier n’importe quel objet. Après l’`await` :

- les variables locales, les valeurs déjà lues, les champs `readonly` et la longueur des tableaux sont conservés ;
- rien n’est connu des autres champs ni des éléments des tableaux, même pour un objet que le membre a créé, et les invariants de classe ne sont plus connus. Un test, ou un `assume` explicite, redonne l’information ;
- un `ensures` de l’appelé qui parle du tas valait à la fin de la tâche, et peut ne plus valoir quand l’appelant reprend. Un `ensures` sur `result` est conservé.

Règles :

- l’opérande de `await` est directement l’appel d’une méthode qui a un contrat, avec ou sans `ConfigureAwait`. Une tâche gardée dans une variable, passée en argument ou oubliée n’est pas supportée (`NotSupportedInVerifiedCode`) ;
- une méthode vérifiée qui retourne une tâche est `async`, et une méthode `async` retourne une tâche : `async void` et les autres types ne sont pas supportés. Une méthode sans `async`, comme `Task F() => G();`, est donc refusée ;
- les invariants de classe que le membre suppose à l’entrée doivent valoir à chaque `await` (`InvariantMightNotHoldAtCall`), parce que l’autre code voit les objets ;
- un `await` dans un `foreach` sur un tableau ou une collection n’est pas supporté : l’autre code peut changer la collection ;
- le guard `otherwise` d’une méthode `async` fait partie du corps : l’exception est dans la tâche.

Le vérificateur suppose que l’autre code ne s’exécute que pendant les `await` : deux threads qui modifient le même objet en même temps restent hors du périmètre.

## Itérateurs

Tests : `31-iterateurs.cs`.

Le contrat d’une méthode qui retourne `IEnumerable<T>` et dont le corps contient `yield` décrit la **suite de ses éléments** : `result` est de type `seq<T>`, et les `ensures` valent à la fin de l’itération. Dans le code ghost du corps (invariants de boucle, `assert`), `result` est la suite des éléments déjà produits, sauf si une variable ou un paramètre porte ce nom.

```csharp
public static IEnumerable<int> Range(int start, int count)
    requires 0 <= count && start + count <= int.MaxValue
    ensures result.Length == count
    ensures forall int i in 0..count => result[i] == start + i
{
    for (int k = 0; k < count; k++)
        invariant 0 <= k && k <= count && result.Length == k
        invariant forall int i in 0..k => result[i] == start + i
    {
        yield return start + k;
    }
}

foreach (int value in Range(5, 3))
    ghost index i
{
    assert value == 5 + i;
}
```

L’itérateur et la boucle qui le parcourt s’exécutent tour à tour :

- pendant un `yield return`, le code de l’appelant peut modifier n’importe quel objet. L’itérateur ne garde que ses variables locales, les champs `readonly` et la longueur des tableaux, comme après un `await`. Un `ensures` qui parle du tas décrit la fin de l’itération, et la boucle n’en tire donc rien sur l’état courant ; `old(e)` est l’état de l’appel, que la boucle connaît ;
- entre deux éléments, et après le dernier, l’itérateur peut modifier les objets qui sont plus récents que son appel, dont ceux qu’il a donnés. La boucle ne garde rien de leur état. Les objets plus anciens sont inchangés ;
- la boucle connaît la suite entière dès le premier élément, même si elle s’arrête avant la fin : l’itérateur est prouvé quoi que fasse l’appelant.

Règles :

- un itérateur est parcouru par un `foreach` **là où il est appelé**. Un appel gardé dans une variable, passé en argument ou retourné n’est pas supporté (`NotSupportedInVerifiedCode`), parce que le corps ne s’exécuterait pas dans l’état où la précondition est prouvée ;
- un itérateur se termine, ne lève pas d’exception et n’écrit que ses propres objets : `decreases *`, `throws` et `modifies` ne sont pas supportés ;
- un itérateur est une méthode qui retourne `IEnumerable<T>`. Les accesseurs, `IEnumerator<T>`, les types non génériques, `IAsyncEnumerable<T>`, les fonctions locales, `pure` et `ghost` ne sont pas supportés. Un itérateur ne remplace qu’un itérateur : une méthode abstraite ou d’interface qui retourne `IEnumerable<T>` décrit l’objet, et non ses éléments ;
- un `yield return` dans un `try`, ou dans un `foreach` sur un tableau ou une collection, n’est pas supporté : l’appelant peut changer la collection. Un `foreach` sur un autre itérateur est permis ;
- un itérateur ne garantit pas les invariants de classe à la fin, parce que l’appelant a pu les changer. La boucle garde ceux qu’elle connaît ;
- le guard `otherwise` fait partie du corps : l’exception est levée quand l’itération commence.

## Spans

Tests : `32-spans.cs`.

`Span<T>` et `ReadOnlySpan<T>` sont des fenêtres sur un tableau : le tableau, l’indice du premier élément et la longueur. Dans `modifies` et `reads`, un span désigne **ses éléments** : les autres éléments du tableau sont inchangés.

```csharp
public static void Fill(Span<int> target, int value)
    modifies target
    ensures forall i in 0..target.Length => target[i] == value
{ ... }

public static void Halves(int[] a)
    requires a.Length == 10
    modifies a
    ensures forall i in 0..5 => a[i] == 1
    ensures forall i in 5..10 => a[i] == 2
{
    Fill(a.AsSpan(0, 5), 1);
    Fill(a.AsSpan(5), 2);    // les cinq premiers éléments sont inchangés
}
```

| Opération | Sens |
| --- | --- |
| `s[i]`, `s[^i]` | lecture ou écriture d’un élément ; `IndexOutOfRange` si l’indice n’est pas dans le span |
| `s.Slice(i)`, `s.Slice(i, n)`, `a.AsSpan(...)`, `new Span<T>(a, i, n)` | une partie ; `IndexOutOfRange` si elle dépasse |
| `s[i..j]` | dans le code, une partie. Dans un contrat, une `seq<T>`, comme pour un tableau : `modifies s.Slice(0, n)` donne la partie d’un cadre |
| conversion d’un tableau, ou d’un `Span<T>` en `ReadOnlySpan<T>` | les mêmes éléments ; un tableau `null` donne un span vide |
| `[a, b]`, `stackalloc T[n]` | un nouveau tableau. Le contenu de `stackalloc` sans initialiseur est inconnu, parce que `[SkipLocalsInit]` le laisse indéfini |
| `Clear`, `Fill`, `CopyTo`, `ToArray` | contrats du prélude. `CopyTo` accepte deux parties qui se chevauchent |

Règles :

- deux spans, ou un span et un tableau, peuvent désigner les mêmes éléments : écrire dans l’un oublie l’autre, sauf si les parties sont prouvées disjointes ;
- une fonction pure qui lit les éléments déclare `reads s` ;
- un `foreach` sur un span interdit d’écrire dans tout le tableau (`CollectionModifiedDuringIteration`) ;
- un span d’un tableau `owned` ne peut pas sortir de l’objet (`OwnedObjectEscapes`) ;
- le vérificateur suppose que le code non vérifié ne crée pas un span sur autre chose qu’un tableau que le code vérifié pourrait aussi nommer (un champ, par `MemoryMarshal`).

Ne sont pas supportés : un span sur le texte d’une `string`, la covariance, les références à un élément (`ref T x = ref s[0]`, `foreach (ref ...)`, `ref s[0]` en argument), les variables de type `Index` et `Range`, `Memory<T>` et les `ref struct` du projet.

## Arithmétique

Tests : `16-arithmetique.cs`.

Le code compilé garde la sémantique de C#, mais le vérificateur exige que les cas dangereux soient impossibles.

| Opération dans le code | Obligation de preuve | Diagnostic |
| --- | --- | --- |
| `+`, `-`, `*`, `++`, `--` sur `int`, `long`… | pas de débordement | `OverflowPossible` |
| conversion explicite `(byte)x` | valeur dans l’intervalle cible | `OverflowPossible` |
| `/`, `%` | diviseur non nul, et pas de `MinValue / -1` | `DivisionByZero`, `OverflowPossible` |
| `unchecked(…)` | aucune : arithmétique modulo 2ⁿ, modélisée exactement | — |
| `integer` | aucune : non borné | — |
| `+`, `-`, `*`, `/`, `++`, `--` sur `decimal` | résultat dans l’intervalle du type, même dans `unchecked` | `OverflowPossible` |
| `/`, `%` sur `decimal` | diviseur non nul | `DivisionByZero` |
| `(int)x` pour un `decimal x` | partie entière dans l’intervalle cible, même dans `unchecked` | `OverflowPossible` |
| `+`, `-`, `*`, `/`, `++`, `--` sur `double` et `float` | aucune pour le débordement : le résultat peut être un infini ou NaN | — |
| `/` sur `double` et `float` | diviseur différent de zéro | `DivisionByZero` |
| `(int)x` pour un `double` ou un `float x` | nombre fini, partie entière dans l’intervalle cible, même dans `unchecked` | `OverflowPossible` |

Comme les contrats sont mathématiques, ils peuvent décrire la valeur exacte sans précaution. Le contrat de `Mid` parle de la vraie moyenne, et seul le code doit éviter le débordement :

```csharp
public static int Mid(int lo, int hi)
    requires 0 <= lo && lo <= hi
    ensures result == (lo + hi) / 2
    => lo + (hi - lo) / 2;        // (lo + hi) / 2 serait rejeté
```

Cette règle diffère du C# par défaut, où le contexte est `unchecked` et où un débordement se produit silencieusement. Ici, la sémantique de l’exécutable ne change pas : un programme vérifié est simplement un programme qui ne déborde jamais.

### decimal

Tests : `24-decimal.cs`.

Le type `decimal` contient les nombres `n / 10^s`, où `|n| < 2^96` et `0 <= s <= 28`. Chaque opérateur calcule le résultat exact, puis l’arrondit à un nombre de ce type. Le vérificateur distingue donc les deux :

- dans le **code compilé**, `+`, `-`, `*` et `/` arrondissent leur résultat, comme à l’exécution ;
- dans les **contrats et le code ghost**, l’arithmétique est exacte : `1` divisé par `3`, puis multiplié par `3`, vaut `1`.

Ce que le vérificateur sait de l’arrondi :

- il conserve l’ordre : si `0 <= b`, alors `a <= a + b` après l’arrondi ;
- son écart avec le nombre exact `x` est au plus `10^-28 * (1 + |x|)` ;
- il ne change pas un nombre de la forme `n / 10^s`, pour `s <= 8`, quand la preuve donne l’entier `n`.

```csharp
public static decimal Discount(decimal price, decimal rate)
    requires 0 <= price
    requires 0 <= rate && rate <= 1
    ensures 0 <= result && result <= price
    => price * rate;
```

Une postcondition `result == a + b` demande de prouver que rien n’est arrondi. Une clause, ou un champ ghost, donne alors le nombre entier de centimes :

```csharp
public static decimal AddCents(decimal a, decimal b)
    requires exists long cents => a + b == cents / 100m
    ensures result == a + b
    => a + b;
```

Règles :

- un résultat hors de l’intervalle du type est refusé (`OverflowPossible`), même dans `unchecked`, parce que `decimal` lève toujours `OverflowException` ;
- la condition d’un guard `otherwise` est exécutée : ses calculs doivent être exacts (`OverflowPossible` sinon), pour que le guard et la précondition disent la même chose ;
- la conversion d’un entier vers `decimal` est exacte. Depuis `integer`, elle doit tenir dans l’intervalle ;
- une expression constante, comme `1m / 3`, a la valeur que le compilateur calcule, donc arrondie, même dans un contrat ;
- `1.0m` et `1.00m` sont égaux et ne se distinguent pas. Rien n’est connu des membres qui montrent l’échelle : `ToString` n’est pas pur, et `GetBits` n’a pas de contrat (`MissingContract`) ;
- `%` est exact, dans le code comme dans les contrats, et son diviseur doit être non nul (`DivisionByZero`). Le reste a le signe du dividende ;
- la conversion d’un `decimal` vers un type entier, `char` ou un enum supprime les décimales : elle va vers zéro. La partie entière doit tenir dans le type (`OverflowPossible`), même dans `unchecked`. Vers `integer`, elle n’a pas d’obligation ;
- les conversions entre `decimal` et la virgule flottante ne sont pas supportées (`NotSupportedInVerifiedCode`), et un `decimal` n’est pas une mesure de terminaison.

```csharp
// Arrondit un prix aux cinq centimes inférieurs.
public static decimal ToFiveCents(decimal price)
    requires 0 <= price && price <= 1000000
    ensures 0 <= result && result <= price
    => price - price % 0.05m;
```

### double et float

Tests : `29-virgule-flottante.cs`.

Une valeur est un nombre de 53 ou 24 bits significatifs, un infini ou NaN. Contrairement à `decimal`, les opérateurs ont **le même sens dans les contrats et dans le code** : ils arrondissent, comme la machine. `ensures result == a + b` est donc prouvé pour `=> a + b` dès que le résultat n’est pas NaN, et `0.1 + 0.2 == 0.3` est faux partout. Un contrat qui serait exact ne pourrait pas parler de NaN ni des infinis, et le vérificateur montrerait des écarts que le programme ne peut pas observer.

```csharp
public static double Discount(double price, double rate)
    requires 0 <= price && price <= 1000000
    requires 0 <= rate && rate <= 1
    ensures 0 <= result && result <= price
    => price * rate;
```

Ce que le vérificateur sait d’un opérateur dont les opérandes sont des nombres :

- le résultat est l’arrondi du résultat exact. L’arrondi conserve l’ordre et ne change pas un nombre du type. Son écart avec le nombre exact `x` est au plus `1,2 * 10^-16 * |x| + 10^-40` pour `double`, et `6 * 10^-8 * |x| + 10^-40` pour `float` ;
- le résultat est un nombre si le résultat exact est dans les limites du type. Sinon, il peut être un infini.

Règles :

- `==` est celui de C# : NaN est différent de lui-même, et `0.0 == -0.0`. Toute comparaison avec NaN est fausse, de sorte que `!(x < y)` ne donne pas `x >= y`. Un paramètre peut être NaN : `requires 0 <= x` l’exclut, comme toute comparaison ;
- le motif `double.NaN` reconnaît NaN, et l’égalité des records aussi, parce qu’elle utilise `Equals` ;
- `double.IsNaN`, `IsFinite`, `IsInfinity`, `IsPositiveInfinity`, `IsNegativeInfinity`, et ceux de `float`, sont connus du vérificateur. `Math` et `MathF` ont les contrats du prélude, et les autres membres, comme `Math.Sin`, en demandent un ;
- le vérificateur ne connaît pas le signe de zéro, dont dépend `1 / 0.0` : le diviseur doit être différent de zéro. Rien n’est connu du quotient par un infini ;
- une opération qui a un infini ou NaN pour opérande ne donne pas un nombre, et rien d’autre n’est connu de son résultat ;
- la conversion d’un entier est exacte jusqu’à `2^53` pour `double` et `2^24` pour `float` ; au-delà, elle arrondit. `float` vers `double` est exact, et `double` vers `float` arrondit ;
- hors de l’intervalle du type, la conversion vers un entier donne une valeur que C# ne spécifie pas : elle est refusée, même dans `unchecked` ;
- `%` et les conversions depuis et vers `decimal` et `integer` ne sont pas supportés (`NotSupportedInVerifiedCode`). Un `double` n’est pas une mesure de terminaison.

Le solveur ne cherche pas les nombres exacts. Une borne arrondie se prouve en citant le nombre qui la donne :

```csharp
double sum = a + b;               // a et b entre 0 et 100
assert sum <= 200;                // 200 est un double : l’arrondi ne le dépasse pas
return sum / 2;                   // au plus 100
```

## Chaînes interpolées

Tests : `25-chaines-interpolees.cs`.

Une chaîne interpolée du code compilé n’est jamais `null`, et rien d’autre n’est connu de son texte : ni son contenu, ni sa longueur. Le format d’un nombre dépend de la culture courante, que les contrats ne décrivent pas. Deux évaluations de `$"{x}"` ne sont donc pas supposées égales.

```csharp
if (amount > balance)
    throw new InvalidOperationException($"Solde insuffisant : {balance}");
```

Règles :

- un trou est une expression comme une autre : ses obligations sont prouvées et ses effets ont lieu, de gauche à droite ;
- un trou contient une valeur de type `string`, `bool`, `char`, `decimal` ou d’un type entier de `sbyte` à `ulong`. Un `string` nul donne un texte vide. Tout autre type appellerait un `ToString` inconnu : il est refusé (`NotSupportedInVerifiedCode`), comme un alignement (`{x,10}`) ou un format (`{x:F2}`) ;
- une chaîne interpolée est refusée dans une clause et dans un membre `pure`, où une expression a toujours la même valeur (`NotSupportedInVerifiedCode`) ;
- la conversion vers `FormattableString` ou vers un autre *handler* est refusée ;
- une chaîne que le compilateur calcule, comme `$"a {"b"}"`, est une constante, permise partout.

## Sous-types

Tests : `17-sous-types.cs`.

Un sous-type restreint un type existant par un prédicat. Il se déclare au niveau de l’espace de noms :

```csharp
type Nat = int n where n >= 0;
type Percent = int p where 0 <= p && p <= 100;
```

- Une valeur de `Nat` s’utilise partout où un `int` est attendu, et sa contrainte est connue sans `requires`.
- Chaque affectation, argument ou retour vers un `Nat` doit prouver la contrainte (`SubsetConstraintViolation`).
- Le type doit être habité : le vérificateur cherche un témoin, par défaut 0 ou la valeur par défaut du type de base (`SubsetTypeMayBeEmpty` sinon). Une forme `witness e` pourra fournir un témoin explicite.
- À l’exécution, `Nat` est un simple `int` : aucun coût.

```csharp
public static Nat PredOk(Nat n)
    requires n > 0
    => n - 1;
```

## Datatypes : hiérarchies fermées de records

Tests : `18-datatypes.cs`.

Les datatypes algébriques de Dafny s’expriment avec des records C# et le modificateur `closed` de C# 15. Un type `closed` est implicitement abstrait : `abstract` ne s’écrit pas. C# 15 réserve les sous-classes à l’assembly du type ; un projet avec contrats est plus strict : aucune sous-classe ne peut être déclarée en dehors du type lui-même (`ClosedTypeExtended`).

```csharp
public closed record Tree
{
    public sealed record Leaf : Tree;
    public sealed record Node(Tree Left, int Value, Tree Right) : Tree;
}
```

Ce que `closed` apporte au vérificateur :

- **Exhaustivité prouvée** : un `switch` sans `default` doit couvrir tous les cas (`MatchNotExhaustive`). Une précondition comme `requires t is Tree.Node` peut rendre un match partiel exhaustif.
- **Terminaison structurelle** : les records positionnels sont immuables, donc construits de bas en haut et acycliques. Un appel récursif sur un sous-terme (`Size(l)`) termine sans `decreases`. Un appel sur un terme reconstruit n’est pas structurel (`TerminationMightFail`).
- **Pas de `reads`** : une fonction pure sur un record immuable ne lit aucun état mutable.

```csharp
public static pure integer Size(Tree t)
    ensures result >= 0
    => t switch
    {
        Tree.Leaf => 0,
        Tree.Node(var l, _, var r) => Size(l) + 1 + Size(r),
    };
```

L’égalité `==` d’un datatype est l’égalité mathématique dans un contrat. Dans du code compilé, elle n’est acceptée que si le programme calcule la même : un composant dont la classe peut redéfinir `Equals` (classe non scellée, interface, paramètre de type) est refusé (`NotSupportedInVerifiedCode`). Un record qui déclare son propre `Equals` n’est pas un datatype.

## Unions

Tests : `33-unions.cs`.

Une déclaration `union` de C# 15 regroupe des types qui existent déjà. Dans du code vérifié, une union est un datatype : sa valeur est l’un des cas, avec un contenu de ce type.

```csharp
public sealed record NotReady(int MissingDays);
public sealed record Reading(decimal Value);
public union Rsi(NotReady, Reading);

public static Rsi At(int days)
    requires 0 <= days
    ensures days >= 15 ==> result is Reading
    => days < 15 ? new NotReady(15 - days) : new Reading(50m);
```

- La conversion d’une valeur d’un cas vers l’union donne ce cas, avec cette valeur pour contenu. `new Rsi(x)` a le même sens.
- `u is A` teste le cas, et `u is A x` donne le contenu à `x`. Les autres motifs (constante, relationnel, propriétés d’un cas) portent sur le contenu, comme en C#. `u is null` teste la valeur vide.
- Un `switch` sans `default` doit couvrir tous les cas (`MatchNotExhaustive`). Une précondition comme `requires u is Reading` peut rendre un match partiel exhaustif.

**Jamais vide.** À l’exécution, une union a aussi une valeur vide, celle de `default(Rsi)`, dont `Value` est `null` : un `switch` qui couvre tous les cas lève alors `SwitchExpressionException`. Le type `Rsi` exclut cette valeur, comme `string` exclut `null` : un paramètre, un résultat, un champ ou un élément de tableau de type `Rsi` n’est jamais vide, et le code qui crée une union le prouve, avec les diagnostics de `null`.

| Création de la valeur vide | Diagnostic |
| --- | --- |
| `default(Rsi)`, `default` converti en `Rsi` ou en un tuple qui contient une union, `new Rsi()` | `NotSupportedInVerifiedCode` |
| conversion d’un cas qui peut être `null` (un `Reading?`), puis affectation ou retour | `NullForgivingUnproven` |
| la même conversion passée en argument | `PreconditionMightNotHold` |
| `new Rsi[n]` avec `n > 0` | `NonNullArrayNotInitialized` |
| champ de type `Rsi` sans valeur à la fin du constructeur | `NonNullFieldNotInitialized` |

**Cas disjoints.** Un motif teste le type du contenu, et non le cas qui a servi à construire l’union : avec deux cas qui se recouvrent, comme une classe et sa sous-classe, une valeur construite par l’un est aussi reconnue par l’autre. Les cas doivent donc être disjoints : chacun est un type valeur non nullable, une classe scellée ou un datatype `closed`, et aucun ne se convertit implicitement en un autre.

Sont refusés (`NotSupportedInVerifiedCode`) :

- une union dont les cas peuvent se recouvrir (interface, classe non scellée, paramètre de type, conversion de l’un vers l’autre), là où elle sert ;
- les membres d’une union, dont `Value`, `Equals` et `ToString` : seuls ses constructeurs, qui créent un cas, ont un sens ;
- une union générique, ou dont le corps déclare des membres ;
- un motif d’union sur une valeur `Rsi?` ;
- un type marqué `[Union]` sans déclaration `union`, ainsi que ses conversions et ses motifs d’union.

Une union déclarée dans une autre assembly vérifiée est supportée : ses contrats en métadonnées disent que c’est une déclaration `union`, ce que les métadonnées seules ne disent pas. Sur `net11.0`, le framework contient `UnionAttribute` et `IUnion`. Sur `net10.0`, qui n’a ni l’un ni l’autre, le projet les déclare lui-même dans `System.Runtime.CompilerServices`, comme C# le demande pour tout type du compilateur absent du framework (sinon `CS0518`) ; `Probatum.Contracts` n’en fournit pas de copie, qui entrerait en conflit avec celle de `net11.0`. Le constructeur d’`Attribute` n’a pas de contrat : la déclaration de `UnionAttribute` porte `[NotVerified]`.

## Héritage et interfaces

Tests : `19-heritage.cs`.

Les contrats suivent le principe de substitution de Liskov : un objet dérivé doit pouvoir remplacer l’objet de base sans surprendre l’appelant.

| Clause | Dans un override ou une implémentation | Diagnostic |
| --- | --- | --- |
| `requires` | peut être **affaiblie** : doit être impliquée par celle de la base | `OverridePreconditionTooStrong` |
| `ensures` | **héritée** et combinée par conjonction ; on peut en ajouter | `InheritedPostconditionMightNotHold` |
| `modifies`, `reads` | ne peut pas s’élargir | `ModifiesViolation`, `ReadsViolation` |
| `throws` | ne peut pas déclarer de nouvelle exception | `UndeclaredException` |

Les membres d’interface portent des contrats, terminés par `;` :

```csharp
public interface IShape
{
    pure integer Area()
        ensures result >= 0;
}
```

Une implémentation hérite du contrat sans le répéter, et doit le respecter. Un appel virtuel ou via l’interface est vérifié contre le contrat déclaré dans le type statique de l’appel. C’est ce qui rend les appels virtuels prouvables sans connaître la classe concrète.

Il en va de même d’une méthode `static` qui implémente un membre `static abstract`, appelé par `T.M()` pour un paramètre de type `T` contraint par l’interface. Un membre hérité d’une classe de base qui n’implémente pas l’interface n’est vérifié que contre son propre contrat : quand il implémente un membre d’interface qui a un contrat, la classe dérivée est refusée (`NotSupportedInVerifiedCode`, sur sa déclaration). Tout membre du code vérifié a un contrat, même sans clause, et un membre sans contrat ne peut pas être appelé (`MissingContract`). La classe est acceptée si elle déclare de nouveau le membre, ou si la classe de base implémente elle-même l’interface, avec les mêmes annotations de nullabilité.

## Contrats hors bande

Tests : `20-contrats-hors-bande.cs`.

Le code de la BCL et des packages NuGet n’a pas de contrats. Un bloc `contracts for` leur en ajoute sans toucher à leur code. Sans lui, chaque appel à une bibliothèque serait une boîte noire impossible à utiliser dans une preuve.

```csharp
contracts for System.Collections.Generic.List<T>
{
    public ghost seq<T> Model { get; }

    public List()
        ensures Model == [];

    public int Count { get ensures result == Model.Length; }

    public void Add(T item)
        modifies this
        ensures Model == old(Model) + [item];
}
```

- Chaque membre déclaré doit exister dans le type cible avec la même signature (`ContractTargetNotFound`).
- Les contrats sont **supposés** : ils ne sont pas prouvés contre le code de la bibliothèque. Un contrat faux est donc une source d’incohérence, au même titre qu’un `assume`.
- Un bloc peut ajouter des membres ghost (`Model`) qui n’existent pas dans le type réel.
- Les contrats d’accesseurs se placent après `get` ou `set`.
- Un accesseur `get` est implicitement `pure`, sauf s’il déclare un `modifies`. Les méthodes doivent écrire `pure` pour être utilisables dans un contrat.
- Les arguments de type du bloc (`List<T>`) sont les noms que le bloc donne aux paramètres de type de la cible. Les paramètres des méthodes peuvent aussi être renommés.
- Un membre ne peut avoir qu’un seul contrat hors bande : deux contrats supposés ensemble pourraient se contredire (`ContractSyntaxError`). Celui d’un membre du prélude est remplacé.
- Ces blocs sont prévus pour être distribués en packages de contrats (par exemple un package de contrats pour la BCL).

## Compatibilité et désambiguïsation syntaxique

Tests : `00-compatibilite.cs`.

Aucun mot-clé réservé n’est ajouté. Tous les nouveaux mots sont **contextuels**, comme `where` ou `await` : ils n’ont un sens spécial qu’à une position précise et restent utilisables comme identifiants partout ailleurs.

| Mots | Position où ils sont reconnus |
| --- | --- |
| `requires`, `ensures`, `modifies`, `reads`, `decreases`, `throws`, `otherwise` | entre une signature et son corps |
| `invariant` | entre un en-tête de boucle et son corps, ou comme membre de classe |
| `pure`, `ghost`, `lemma`, `opaque`, `owned`, `closed` | parmi les modificateurs |
| `assert`, `assume`, `reveal`, `calc`, `forall` | en début d’instruction |
| `result`, `old`, `fresh`, `unchanged`, `forall`, `exists`, `sum`, `count`, `min`, `max` | dans une expression de contrat ou ghost |
| `type` | déclaration au niveau de l’espace de noms |
| `contracts for` | déclaration au niveau de l’espace de noms |

Nouveaux jetons : `==>` et `<==>`. Aucune séquence de C# valide ne produit ces jetons aujourd’hui, donc leur ajout ne casse rien.

### Ambiguïtés résolues

- **Instruction ou appel** : si une méthode nommée `assert` (ou `assume`, `reveal`) est visible, `assert(x);` reste un appel de méthode, avec l’avertissement `ContractKeywordShadowed`.
- **`=>` dans une clause** : il n’introduit jamais de lambda sans parenthèses. Au niveau d’une clause, il termine la clause et ouvre le corps d’expression. Après `in <plage>`, c’est la flèche du quantificateur. Une lambda dans un contrat s’écrit avec parenthèses : `(x) => …`.
- **`result`** : dans un `ensures`, il désigne toujours la valeur retournée. Un paramètre ou une variable locale du même nom est une erreur (`ResultIsAmbiguous`).
- **`is T` avant un corps de bloc** : la règle de C# s’applique, une `{` après le type d’un motif ouvre un motif de propriétés. `ensures result is T` suivi d’un corps `{ … }` est donc une erreur de syntaxe ; on écrit `ensures (result is T)` ou un corps d’expression.
- **Activation** : toute la syntaxe est derrière `LangVersion=preview` ou le flag `-features:contracts`.

## Périmètre de vérification et frontières

Tests : `21-visibilite.cs`, `22-perimetre.cs`.

### Activation

La vérification est activée par projet avec la propriété MSBuild `<VerifyContracts>true</VerifyContracts>`. Un type ou un membre peut en sortir avec `[NotVerified]`, ce qui permet une adoption progressive dans un code existant.

### Contrats entre assemblies

Les contrats d’un projet voyagent avec son assembly, dans un attribut : le projet qui la référence les lit sans les sources. Il voit ce qu’un appelant a le droit de voir :

- les contrats des membres, les sous-types, les membres ghost, les datatypes, les unions et les blocs `contracts for` ;
- le corps d’une fonction `pure` et la condition d’un `invariant` restent cachés : l’appelant sait que l’invariant existe et qu’il est respecté, sans savoir ce qu’il dit. Une fonction `pure` publique utile aux clients déclare donc un `ensures` ;
- un contrat qui mentionne un élément que le client ne voit pas rend le membre inutilisable (`NotSupportedInVerifiedCode`), jamais silencieusement plus faible ;
- la terminaison est prouvée à travers les assemblies : un membre importé qui peut appeler un membre redéfinissable est supposé pouvoir rappeler les overrides du client.

Ne sont pas transportés en v1 : les méthodes ghost génériques ou virtuelles, les opérateurs, les événements et les implémentations explicites d’interface.

### Appels hors du périmètre

Dans du code vérifié, appeler un membre **sans contrat** (code non vérifié, package NuGet, BCL) est une erreur (`MissingContract`). La correction est un bloc `contracts for`. Le vérificateur ne suppose jamais un contrat implicite : c’est la garantie qu’une preuve ne repose sur rien de caché.

Le vérificateur embarque un **prélude** minimal de contrats, toujours chargé : le constructeur, `ReferenceEquals`, `Equals`, `GetHashCode` et `ToString` d’`object` ; `string.Length`, l’indexeur de `string` et `string.IsNullOrEmpty` ; les tableaux et `Arrays.Create` ; les constructeurs des exceptions courantes (`Exception`, `ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `ArithmeticException`, `DivideByZeroException`, `FormatException`, `IndexOutOfRangeException`, `InvalidCastException`, `InvalidOperationException`, `KeyNotFoundException`, `NotImplementedException`, `NotSupportedException`, `NullReferenceException`, `OverflowException`, `TimeoutException`). La liste fait foi : elle est dans `src/Verifier/Verifier.Prelude/Contracts.cs`. Tout le reste de la BCL (collections, LINQ…) vient de packages de contrats séparés, versionnés avec la BCL qu’ils décrivent.

Le prélude décrit aussi `Math` et `MathF`. Tests : `30-math.cs`. Ces membres sont `pure`, donc utilisables dans les contrats :

- `Abs`, `Min`, `Max`, `Sign` pour tous les types numériques, et `Clamp` pour les entiers et `decimal` : le résultat est donné exactement. `Abs(int.MinValue)`, un `Clamp` dont les bornes sont inversées et `Sign(double.NaN)` sont des erreurs (`PreconditionMightNotHold`). `Min` et `Max` donnent NaN dès qu’un argument est NaN ;
- `Floor`, `Ceiling`, `Truncate`, `Round` de `decimal`, `double` et `float` : le côté et l’écart (moins de 1, ou au plus 0,5 pour `Round`). Pour `decimal`, le résultat est entier : `result % 1 == 0`. `Math.Round(d, n)` est à 0,005 de `d` au plus dès que `n >= 2`. Un `MidpointRounding` est `ToEven` ou `AwayFromZero` ;
- `Sqrt` de `double` et `float` : NaN pour un nombre négatif ; sinon un nombre positif, du même côté de 1 que son argument, et entre 1 et lui.

Le contrat dit moins que la documentation : il ne donne pas la précision de `Sqrt`, ni le choix de `Round` à égale distance de deux nombres. Un bloc `contracts for` d’un projet ou d’un package **remplace** celui du prélude pour les membres qu’il décrit, et eux seuls.

Dans l’autre sens, du code non vérifié peut appeler du code vérifié ; seuls les guards `otherwise` le protègent à l’exécution. Les API publiques d’une bibliothèque vérifiée devraient donc utiliser `otherwise` sur leurs préconditions.

### Visibilité des contrats

Un appelant doit pouvoir lire et établir le contrat qu’on lui impose. Un `requires` ou un `ensures` ne peut donc mentionner que des membres **au moins aussi visibles** que la méthode (`ContractVisibilityViolation`). Pour exposer un état interne, on déclare une propriété `pure` ou un membre `ghost` publics. Le corps d’un prédicat (comme `Valid()`) peut lire des champs privés, et les invariants de classe aussi.

### Lambdas

Une lambda n’est acceptée dans du code vérifié que comme argument d’un paramètre déclaré `pure Func<…>`. Elle est alors vérifiée pure et totale (`LambdaNotPure` sinon), et le vérificateur peut raisonner sur ses appels. Les délégués sans contrat tombent sous `MissingContract`.

### Stabilité des preuves

Une preuve qui passe doit passer à chaque compilation. Le vérificateur fixe la graine aléatoire du solveur, utilise une limite de ressources (`rlimit`) déterministe plutôt qu’un temps réel, et vérifie chaque méthode isolément. Un dépassement est signalé `VerificationResourceExceeded`, jamais comme un succès.

### Couverture des contrats

Tests : `src/Verifier/Tests/Coverage/coverage.cs`.

Une preuve dit que le code respecte ses contrats, pas que les contrats décrivent tout le code. La propriété MSBuild `<VerifyContractsCoverage>true</VerifyContractsCoverage>` signale les valeurs du code qu’aucun contrat ne décrit (avertissement `NotCoveredByContract`). Elle est désactivée par défaut.

- **Valeurs suivies** : ce qui est affecté (variable, champ, élément de tableau), ce qui est retourné (`yield return` compris), et les composantes d’un datatype ou d’un tuple.
- **Valeur couverte** : la preuve d’un contrat du membre (`ensures`, `throws … ensures`, invariant de classe) a besoin d’elle, directement ou à travers un `assert`, un `calc` ou un invariant de boucle. Servir à un contrôle du code (débordement, index, terminaison) ne suffit pas : le contrat resterait prouvé avec toute autre valeur qui passe ce contrôle.
- **Non signalés** : le code ghost, les membres sans postcondition (une fonction `pure` sans `ensures` est une définition), et les membres dont une preuve échoue.
- **Page** : le build écrit aussi `probatum-coverage/index.html`, dans le dossier intermédiaire. Elle montre les valeurs dans leur source, et ce que les preuves admettent : membres `[NotVerified]`, `assume` et blocs `contracts for`. Elle compte les valeurs, mais ne donne pas de pourcentage : un nombre élevé ressemblerait à une garantie.
- **Sans effet sur les preuves** : le rapport vient d’une seconde exécution du solveur, après la vérification. Si elle ne conclut pas, l’avertissement porte sur le membre et le dit.

**L’absence d’avertissement ne prouve pas que le contrat est complet.** Un contrat faible peut dépendre d’une valeur sans la décrire entièrement (`ensures result > 0`), et aucun outil ne signale la propriété à laquelle personne n’a pensé.

## Catalogue des diagnostics

La suite de tests attend ces diagnostics par leur nom. Le nom et l’identifiant sont stables. Les avertissements n’empêchent pas la preuve. Toute construction hors périmètre de la v1 produit en plus `NotSupportedInVerifiedCode` (voir Décisions de conception).

| Identifiant | Diagnostic | Niveau | Catégorie | Sens |
| --- | --- | --- | --- | --- |
| `FV0001` | `PreconditionMightNotHold` | erreur | contrats | précondition non prouvée au site d’appel |
| `FV0002` | `PostconditionMightNotHold` | erreur | contrats | postcondition non prouvée |
| `FV0003` | `ExceptionalPostconditionMightNotHold` | erreur | exceptions | postcondition `throws … ensures` non prouvée |
| `FV0004` | `InheritedPostconditionMightNotHold` | erreur | héritage | contrat de la base ou de l’interface violé |
| `FV0005` | `OverridePreconditionTooStrong` | erreur | héritage | `requires` renforcée dans un override |
| `FV0006` | `AssertionMightNotHold` | erreur | preuve | `assert` non prouvé |
| `FV0007` | `CalcStepMightNotHold` | erreur | preuve | étape de `calc` non prouvée |
| `FV0008` | `InvariantMightNotHoldOnEntry` | erreur | boucles | invariant faux avant la boucle |
| `FV0009` | `InvariantMightNotBeMaintained` | erreur | boucles | invariant non préservé par une itération |
| `FV0010` | `CollectionModifiedDuringIteration` | erreur | boucles | collection modifiée dans son `foreach` |
| `FV0011` | `InvariantMightNotHoldOnExit` | erreur | classes | invariant de classe rompu à la sortie |
| `FV0012` | `InvariantMightNotHoldAtCall` | erreur | classes | appel public pendant que l’invariant est rompu |
| `FV0013` | `OwnedObjectEscapes` | erreur | classes | objet `owned` exposé à l’extérieur |
| `FV0014` | `TerminationMightFail` | erreur | terminaison | mesure non décroissante ou introuvable |
| `FV0015` | `DecreasesStarNotAllowed` | erreur | terminaison | `decreases *` hors d’une méthode `decreases *` |
| `FV0016` | `ModifiesViolation` | erreur | tas | écriture hors du cadre `modifies` |
| `FV0017` | `ReadsViolation` | erreur | tas | lecture hors du cadre `reads` |
| `FV0018` | `ImpureCallInContract` | erreur | pureté | appel non pur dans un contrat |
| `FV0019` | `WriteInPureMethod` | erreur | pureté | écriture dans une méthode `pure` |
| `FV0020` | `LambdaNotPure` | erreur | pureté | lambda passée à un `pure Func` qui n’est pas pure et totale |
| `FV0021` | `WriteInGhostContext` | erreur | ghost | écriture du tas depuis un lemme ou du code ghost |
| `FV0022` | `GhostInCompiledCode` | erreur | ghost | valeur ghost qui influence le code compilé |
| `FV0023` | `QuantifierNotCompilable` | erreur | ghost | quantificateur non borné dans du code compilé |
| `FV0024` | `IndexOutOfRange` | erreur | bonne formation | index hors bornes (code ou contrat) |
| `FV0025` | `KeyNotInMap` | erreur | bonne formation | clé absente d’une `map` |
| `FV0026` | `EmptyRangeInMinMax` | erreur | bonne formation | `min` ou `max` sur une plage peut-être vide |
| `FV0027` | `DivisionByZero` | erreur | arithmétique | diviseur peut-être nul |
| `FV0028` | `OverflowPossible` | erreur | arithmétique | débordement ou conversion qui tronque |
| `FV0029` | `NullDereference` | erreur | nullabilité | déréférencement peut-être null |
| `FV0030` | `NullForgivingUnproven` | erreur | nullabilité | `!` sans preuve que la valeur est non nulle |
| `FV0031` | `NonNullFieldNotInitialized` | erreur | nullabilité | champ non-nullable non initialisé |
| `FV0032` | `NonNullArrayNotInitialized` | erreur | nullabilité | tableau non-nullable créé avec des éléments null |
| `FV0033` | `SubsetConstraintViolation` | erreur | sous-types | contrainte du sous-type non prouvée |
| `FV0034` | `SubsetTypeMayBeEmpty` | erreur | sous-types | aucun témoin pour le sous-type |
| `FV0035` | `MatchNotExhaustive` | erreur | datatypes | `switch` qui ne couvre pas tous les cas |
| `FV0036` | `ClosedTypeExtended` | erreur | datatypes | sous-classe d’un type `closed` hors du type |
| `FV0037` | `UndeclaredException` | erreur | exceptions | exception levée ou propagée sans déclaration |
| `FV0038` | `MissingContract` | erreur | périmètre | appel à un membre sans contrat depuis du code vérifié |
| `FV0039` | `ContractVisibilityViolation` | erreur | périmètre | contrat qui mentionne un membre moins visible que la méthode |
| `FV0040` | `ContractTargetNotFound` | erreur | hors bande | membre absent du type cible |
| `FV0041` | `VerificationResourceExceeded` | erreur | solveur | limite de ressources atteinte, preuve non conclue |
| `FV0042` | `OldNotAllowedHere` | erreur | syntaxe | `old` hors contexte à deux états |
| `FV0043` | `UnknownLabel` | erreur | syntaxe | label inconnu dans `old@label` |
| `FV0044` | `ResultInVoidMethod` | erreur | syntaxe | `result` dans une méthode `void` |
| `FV0045` | `ResultIsAmbiguous` | erreur | syntaxe | un paramètre ou une variable s’appelle `result` |
| `CS9900` | `ContractSyntaxError` | erreur | syntaxe | clause mal formée |
| `FV0046` | `AssumeStatement` | avertissement | preuve | fait admis sans preuve |
| `FV0047` | `NoTriggerFound` | avertissement | preuve | quantificateur sans trigger, preuve instable |
| `FV0048` | `ContractKeywordShadowed` | avertissement | syntaxe | un membre existant masque un mot-clé de contrat |
| `FV0049` | `NotSupportedInVerifiedCode` | erreur | périmètre | construction hors du périmètre de la v1 |
| `FV0050` | `SolverNotAvailable` | erreur | solveur | solveur introuvable ou d’une autre version que celle attendue |
| `FV0051` | `NotCoveredByContract` | avertissement | preuve | valeur du code dont aucun contrat ne dépend, avec l’option de couverture |

## Décisions de conception

Chaque décision privilégie la **soundness** (une preuve acceptée est vraie) puis la **lisibilité des contrats**, avant la commodité d’adoption. Le critère de qualité visé : aucune preuve ne repose sur une hypothèse implicite.

| Question | Décision | Raison |
| --- | --- | --- |
| Méthodologie du tas | Un seul encodage noyau : les **dynamic frames** (B). La méthodologie A (`invariant`, `owned`) est du sucre désucré vers B. | Un seul modèle du tas à rendre sound et à tester ; B est éprouvé par Dafny et couvre les structures partagées ; A garde la concision pour les cas simples. |
| Suspension de l’invariant | Implicite : une méthode publique d’instance suppose et rétablit `Valid()`. Pas de bloc `expose`. | Le désucrage vers B rend la suspension naturelle et la réentrance est déjà couverte par la précondition `Valid()` de l’appelé. |
| Arithmétique des contrats | Mathématique. | Un contrat décrit l’intention ; un contrat qui déborde serait lui-même un bug. Pratique d’ACSL, Why3 et Dafny. |
| Arithmétique de `decimal` | Exacte dans les contrats, arrondie dans le code compilé. | Un contrat reste mathématique. Traiter `decimal` comme un réel partout prouverait `1m / 3 * 3 == 1`, qui est faux. |
| Arithmétique de `double` et `float` | Celle de la machine, dans les contrats comme dans le code. | Un infini et NaN n’ont pas de valeur exacte. Un `double` traité comme un réel prouverait `x == x` et `0.1 + 0.2 == 0.3`, qui sont faux. |
| Débordement dans le code | Interdit sauf `unchecked(…)`, y compris en contexte `checked`. L’exécutable ne change pas. | Un débordement silencieux est un bug ; l’opt-out est explicite et localisé. |
| Visibilité | Un contrat ne mentionne que des membres au moins aussi visibles que la méthode (`ContractVisibilityViolation`). | Un appelant doit pouvoir établir ce qu’on exige de lui. |
| Exceptions | Toute exception doit être déclarée dans le code vérifié. L’adoption progressive passe par le périmètre (`VerifyContracts`, `[NotVerified]`), pas par un mode permissif. | Une exception non déclarée invalide toute postcondition de l’appelant. |
| Code sans contrat | Appel interdit depuis du code vérifié (`MissingContract`) ; prélude minimal fourni, reste via `contracts for`. | Supposer un contrat par défaut serait une hypothèse cachée. |
| Tableaux non-nullables | Collection expressions ou `Arrays.Create(length, init)`. Pas de nouvelle syntaxe. | Ferme le trou des NRT sans étendre le langage. |
| `foreach` | Clause `ghost index i` sur toute collection munie d’un `Model`. | Réutilise le modèle `seq` déjà nécessaire pour les contrats. |
| Dépliage (fuel) | 2 par défaut, `[Fuel(n)]` par fonction, `opaque` pour 0. | Compromis de Dafny entre automatisme et stabilité. |
| Stabilité | Graine fixe, `rlimit` déterministe, une requête par méthode. | Une preuve qui passe doit toujours passer. |

### Hors périmètre de la v1

Ces constructions sont rejetées dans du code vérifié en v1 (diagnostic `NotSupportedInVerifiedCode`), et prévues pour plus tard :

- `await foreach`, `await using` et itérateurs asynchrones ;
- `Memory<T>`, `ref struct` du projet, `unsafe`, pointeurs ;
- concurrence (threads, `lock`, `volatile`) ;
- `dynamic` et réflexion ;
- modules avec raffinement, prédicats à deux états, affectation « such that » (`:|` de Dafny).

Les génériques sont supportés en v1 : un paramètre de type est opaque, et ses contraintes d’interface apportent les contrats de l’interface.

### Limites connues de la v1

Le vérificateur préfère refuser un programme juste qu’accepter un programme faux. Ces refus sont connus :

| Construction | Comportement en v1 |
| --- | --- |
| `%` de `double` et `float`, leurs conversions depuis et vers `decimal` et `integer`, fonctions locales récursives, génériques ou converties en délégué, chaînes interpolées avec un format, un alignement ou un trou d’un autre type que `string`, `bool`, `char`, `decimal` et les entiers, événements | `NotSupportedInVerifiedCode` |
| argument `ref` ou `out` qui n’est pas une variable locale ou un paramètre distinct des autres arguments | `NotSupportedInVerifiedCode` |
| opérateur défini par l’utilisateur sur des valeurs nullables ou sur un composant d’un tuple comparé avec `==`, déconstruction imbriquée, covariance des tableaux | `NotSupportedInVerifiedCode` |
| conversion de `object` vers `string` ou un type valeur | `NotSupportedInVerifiedCode` |
| conversion vers une classe dérivée qui peut échouer | `UndeclaredException` : `InvalidCastException` se prouve impossible avec `is` |
| `x.Value` sur un `T?` sans preuve | `NullDereference` |
| déréférencement d’une valeur d’un paramètre de type que ses contraintes n’empêchent pas d’être `null`, argument de type qui peut être `null` pour un paramètre de type dont les contraintes l’excluent | `NotSupportedInVerifiedCode` |
| conversion qui n’existe que si l’on ignore la nullabilité des arguments de type (`Cell<string>` vers `Cell<string?>` ou vers `IStore<string?>`), hors covariance d’un paramètre `out` | `NotSupportedInVerifiedCode` |
| taille de tableau négative | `OverflowPossible` |
| membre d’interface qui a un contrat, implémenté par un membre hérité d’une classe de base qui n’implémente pas l’interface avec les mêmes annotations de nullabilité | `NotSupportedInVerifiedCode` |
| type référence hors d’un contexte `#nullable enable` | traité comme non nullable |
| deux objets munis d’un invariant | rien ne dit que leurs objets `owned` sont distincts : écrire la méthode avec la méthodologie B si elle en dépend |
| classe avec invariant qui implémente une interface | `OverridePreconditionTooStrong` si l’interface ne demande pas l’invariant |
| tâche qui n’est pas attendue là où elle est créée, méthode qui retourne une tâche sans `async`, `async void`, `await` dans un `foreach` sur un tableau ou une collection | `NotSupportedInVerifiedCode` |
| itérateur qui n’est pas parcouru là où il est appelé, qui a une clause `throws`, `modifies` ou `decreases *`, `yield return` dans un `try` ou dans un `foreach` sur un tableau ou une collection | `NotSupportedInVerifiedCode` |
| span sur le texte d’une `string`, référence à un élément d’un span, variable de type `Index` ou `Range` | `NotSupportedInVerifiedCode` |
| témoin d’un sous-type | cherché parmi la valeur par défaut, 0, ±1, les constantes de la condition (±1 et opposées) et, pour `string`, `null`, `""` et `"a"` |
| datatype générique qui contient des instances toujours plus grandes de lui-même | `NotSupportedInVerifiedCode` |
| union dont les cas peuvent se recouvrir, union générique ou dont le corps déclare des membres, membres d’une union (`Value`, `Equals`…), motif d’union sur une valeur `U?`, type `[Union]` sans déclaration `union`, valeur vide créée par `default` | `NotSupportedInVerifiedCode` |
| avertissements de C# (analyse des nullables, `switch` non exhaustif) | émis comme sans contrats : l’analyse de flux de Roslyn ne lit pas les contrats. Après `requires s != null`, `Len(s)` reçoit encore `CS8604` ; écrire `Len(s!)`, dont le vérificateur prouve le `!`. Un `switch` qui exclut un cas par une précondition reçoit encore `CS8509`. |
