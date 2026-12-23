# Suite de soundness

Des programmes qui essaient de prouver quelque chose de **faux**, mêlés à leurs variantes correctes. Elle complète la suite d'acceptation (`../Cases`), dont elle reprend les marqueurs `//!`.

Un trou de soundness découvert (une preuve acceptée pour un énoncé faux) donne toujours lieu à un cas ici, dans le même commit que la correction.

| Fichier | Ce qui est attaqué |
|---|---|
| arithmetic.cs | débordements, conversions, `unchecked`, types `integer` |
| control-flow.cs | ordre d'évaluation, `break`, `continue`, `goto case`, `finally`, terminaison |
| contracts.cs | interfaces, `override`, méthodes abstraites, `pure Func` |
| data.cs | datatypes, collections ghost, compréhensions |
| generic-default.cs | `default(T)` et `new T[n]` rendus là où l'appelant suppose les faits du type substitué |
| generic-dereference.cs | déréférencement d'une valeur d'un paramètre de type que ses contraintes n'empêchent pas d'être null, argument de type nullable d'un paramètre de type qui exclut `null` |
| generic-variance.cs | vue d'un type générique dont un argument de type diffère en nullabilité (`Cell<string?>` d'un `Cell<string>`), qui laisse une écriture briser les faits de `T` |
| functions.cs | fonctions pures qui se prouvent elles-mêmes, lemmes circulaires, `opaque`, `assert … by` |
| heap.cs | aliasing, cadres, objets neufs, état statique |
| initialization.cs | constructeurs, initialiseurs, propriétés automatiques, tableaux |
| inherited-implementations.cs | méthode `static` qui implémente un membre `static abstract`, membre hérité d'une classe de base qui n'implémente pas l'interface |
| iteration.cs | `foreach`, chaînes, tranches de tableaux |
| nullable-flow-attributes.cs | `[MaybeNull]`, `[MaybeNullWhen]`, `[AllowNull]` : la valeur peut-être null n'est jamais supposée non nulle, une implémentation n'affaiblit pas son interface |
| nullable-implementations.cs | implémentation ou redéfinition dont l’annotation `?` du résultat ou d’un paramètre est plus faible que celle du membre qu’elle remplace |
| objects.cs | appels virtuels, conversions, constructeurs qui exposent `this`, `override` |
| ownership.cs | invariants de classe, objets `owned` |
| parameters.cs | `ref`, `out`, tuples, génériques, valeurs nullables |
| unions.cs | `union` : valeur vide, cas qui se recouvrent, contenu d'un cas, unions personnalisées `[Union]` |

```bash
dotnet test src/Verifier/Tests/Harness
```
