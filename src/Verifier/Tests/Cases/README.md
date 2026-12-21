# Suite de tests — contrats et preuve formelle pour C#

Chaque fichier couvre une feature de `docs/contracts/SPEC.md`. Il contient des cas **qui doivent être prouvés** et des cas **qui doivent échouer**.

## Conditions de compilation

- Tous les fichiers forment **une seule compilation** (un projet). Le fichier 23 utilise les contrats de `List<T>` déclarés dans le fichier 20.
- `<VerifyContracts>true</VerifyContracts>`, `<LangVersion>preview</LangVersion>`, `<Nullable>` laissé désactivé : chaque fichier qui en dépend porte `#nullable enable`.
- Global usings implicites du SDK .NET (`System`, `System.Collections.Generic`, `System.Linq`…).
- Le prélude de contrats est chargé ; aucun autre package de contrats.

## Convention de marquage

- Une ligne sans marqueur ne doit produire **aucun diagnostic** du vérificateur.
- `//! NomDuDiagnostic` en fin de ligne : une erreur est attendue **sur cette ligne**.
- `//! warning NomDuDiagnostic` : un avertissement est attendu (la preuve passe quand même).
- Plusieurs diagnostics sur une ligne : `//! A, B`.
- Le harnais compare l'ensemble exact (fichier, ligne, nom) attendu et obtenu : un diagnostic manquant **ou en trop** fait échouer le test.

Où chaque diagnostic est attendu :

- précondition : sur le site d'appel (un paramètre non-nullable est une précondition implicite) ;
- postcondition, invariant de boucle, contrainte de type : sur la clause qui échoue ;
- invariant de classe à la sortie : sur la signature de la méthode ;
- construction hors périmètre v1 : sur la signature du membre ou l'instruction ; le reste du membre n'est pas analysé ;
- tout le reste : sur l'instruction ou l'expression concernée.

## Index

| Fichier | Features |
|---|---|
| 00-compatibilite.cs | mots-clés contextuels, non-régression, `[NotVerified]` |
| 01-requires-ensures.cs | `requires`, `ensures`, `result`, `otherwise`, `where` + clauses |
| 02-old-labels.cs | `old(e)`, `old@label(e)` |
| 03-assert-assume.cs | `assert`, `assume` |
| 04-invariants-boucle.cs | `invariant` sur `while` et `for` |
| 05-terminaison.cs | `decreases`, ordre lexicographique, récursion mutuelle, `decreases *` |
| 06-quantificateurs.cs | `forall`, `exists`, `==>`, `<==>`, triggers, bonne formation |
| 07-comprehensions.cs | `sum`, `count`, `min`, `max` |
| 08-purete.cs | `pure`, `reads`, `opaque` / `reveal` |
| 09-ghost.cs | `ghost`, `integer`, `seq`, `set`, `multiset`, `map`, `a[..]` |
| 10-lemmes.cs | `lemma`, `calc`, `assert … by`, instruction `forall` |
| 11-tas-frames.cs | `modifies`, `reads`, `fresh`, `unchanged`, aliasing |
| 12-invariants-classe.cs | `invariant` de classe, `owned` (sucre désucré vers 13) |
| 13-dynamic-frames.cs | `Repr`, `Valid()`, `Model`, `modifies` sur boucle (encodage noyau) |
| 14-exceptions.cs | `otherwise`, `throws … ensures`, exceptions non déclarées |
| 15-nullabilite.cs | NRT rendus *sound*, `Arrays.Create`, `pure Func` |
| 16-arithmetique.cs | débordements, `unchecked`, conversions, division |
| 17-sous-types.cs | `type Nat = int n where n >= 0;` |
| 18-datatypes.cs | `closed record`, exhaustivité, terminaison structurelle |
| 19-heritage.cs | interfaces, `override`, principe de Liskov |
| 20-contrats-hors-bande.cs | `contracts for` (BCL) |
| 21-visibilite.cs | visibilité des membres dans les contrats |
| 22-perimetre.cs | `MissingContract`, prélude, `[NotVerified]`, délégués, hors v1 |
| 23-foreach.cs | `foreach` avec `ghost index` |
| 24-decimal.cs | `decimal` : arrondi, exactitude, débordement, conversions |
| 25-chaines-interpolees.cs | chaînes interpolées : texte opaque, trous |
| 26-nullables.cs | opérateurs et conversions des types valeur nullables, `??=` |
| 27-fonctions-locales.cs | fonctions locales : captures, `return`, exceptions |
| 28-async.cs | `async` et `await` : contrat de la valeur attendue, interférences |
| 29-virgule-flottante.cs | `double` et `float` : arrondi, infinis, NaN, conversions |
| 30-math.cs | contrats de `Math` et de `MathF` |
| 31-iterateurs.cs | itérateurs (`yield`) : suite des éléments, interférences, parcours par `foreach` |
| 32-spans.cs | `Span<T>` et `ReadOnlySpan<T>` : parties de tableaux, cadres par élément, `stackalloc` |
| 33-unions.cs | `union` de C# 15 : conversions, motifs, exhaustivité, valeur vide refusée, cas disjoints |

## Choix sémantiques figés par ces tests

La référence est la section « Décisions de conception » de `docs/contracts/SPEC.md`. Rappel des points qui conditionnent les marqueurs :

1. Clauses après la signature et les `where`, avant `{` ou `=>`, sans `;` (sauf membre sans corps).
2. Clauses lues dans l'ordre ; une clause peut supposer les précédentes pour être bien formée.
3. Arithmétique **mathématique** dans les contrats et le ghost ; dans le code, tout débordement doit être prouvé impossible sauf `unchecked(...)`. `/` et `%` tronquent comme en C#.
4. `integer` = entier non borné (`BigInteger`).
5. `==>` : priorité la plus basse, associatif à droite ; `<==>` juste au-dessus.
6. Dans une clause, `=>` n'est jamais une lambda sans parenthèses.
7. Plages `a..b` semi-ouvertes.
8. `ensures` hérités par conjonction ; un override peut affaiblir `requires`, jamais la renforcer.
9. Toute exception levée ou propagée doit être déclarée (`otherwise`, `throws`).
10. Membres purs d'instance : lisent `this` implicitement.
11. Fuel = 2 par défaut.
12. Nullabilité : erreurs prouvées ; paramètre non-nullable = précondition implicite.
13. Un seul encodage du tas (dynamic frames) ; `invariant`/`owned` sont du sucre.
14. Appel à un membre sans contrat depuis du code vérifié : `MissingContract`.
15. Un contrat ne mentionne que des membres au moins aussi visibles que la méthode.
