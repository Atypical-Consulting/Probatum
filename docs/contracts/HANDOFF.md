# Handoff — vérificateur formel intégré à C# (fork de Roslyn)

## 1. Objectif

Étendre C# avec des spécifications formelles (contrats, invariants, code ghost, lemmes) prouvées à la compilation par un solveur SMT. Cible : parité fonctionnelle avec Dafny, dans une syntaxe qui reste du C#.

Le critère de qualité qui prime sur tout le reste : **une preuve acceptée est vraie**. Un vérificateur qui accepte un programme faux est pire que pas de vérificateur.

## 2. Point de départ

| Élément | Emplacement | État |
|---|---|---|
| Spécification du langage v1 | `docs/contracts/SPEC.md` | arrêtée, source de vérité |
| Décisions de conception | section « Décisions de conception » de la spec | arrêtées |
| Suite d'acceptation | `src/Verifier/Tests/Cases/` (34 fichiers, README) | écrite à la main ; passe entièrement, sans attente modifiée (seul `closed abstract` est devenu `closed` dans `18`, avec l'accord de l'utilisateur) |
| Code | `src/Compilers/CSharp/Portable/Verification/`, `src/Verifier/` | jalons M0 à M9 réalisés (§ 11) |

La suite d'acceptation a été écrite sans compilateur. Aucune de ses attentes ne s'est révélée fausse. Voir § 9 pour la marche à suivre si cela arrive.

## 3. Architecture

```
source C# ──► Lexer/Parser Roslyn (étendus) ──► Syntax tree
          ──► Binder Roslyn (étendu)          ──► Bound tree + contrats liés
          ──► Désucrage                        (invariant/owned → Valid/Repr, foreach → while,
                                                 contrats hérités, préconditions implicites NRT)
          ──► Traduction                       Bound tree ──► IVL
          ──► Transformations IVL              appels → assert pre / havoc frame / assume post
                                               boucles → coupe par invariant
                                               passification (SSA)
          ──► Génération des VC                plus faible précondition sur IVL passif
          ──► Encodage SMT                     SMT-LIB2 + prélude axiomatique
          ──► Solveur                          processus Z3 5.5.0, épinglé
          ──► Diagnostics                      label d'assert → position source, modèle → contre-exemple
          ──► Emit Roslyn (étendu)             ghost effacé, guards otherwise, contrats en métadonnées
```

### Découpage en projets

| Projet | Contenu | Dépend de |
|---|---|---|
| `src/Compilers/CSharp/Portable/` (modifs Roslyn) | jetons, nœuds, parser, binder, hooks | — |
| `src/Compilers/CSharp/Portable/Verification/` | désucrage + traduction Bound tree → IVL (a besoin des types internes) | Verifier.Ivl |
| `src/Verifier/Verifier.Ivl` | AST de l'IVL, printer, parser (pour les tests), transformations | — |
| `src/Verifier/Verifier.VcGen` | passification, WP, découpage par assertion | Verifier.Ivl |
| `src/Verifier/Verifier.Smt` | encodage SMT-LIB, prélude, pilote de processus, lecture des modèles | Verifier.VcGen |
| `src/Verifier/Verifier.Prelude` | contrats `contracts for` du prélude (sources C#) | — |
| `src/Verifier/build` | intégration MSBuild : propriété `VerifyContracts`, compilateur et solveur du dépôt | — |
| `src/Verifier/Tests/Cases` | suite d'acceptation, source de vérité des attentes `//!` | — |
| `src/Verifier/Tests/Soundness` | programmes adverses, qui essaient de prouver du faux (mêmes marqueurs) | — |
| `src/Verifier/Tests/Harness` | harnais d'acceptation (§ 6) et suites du § 8 | tout |
| `samples/Bank` | projet réel, prouvé puis exécuté par la CI ; `-p:Bug=true` doit être refusé | `src/Verifier/build` |
| `src/Verifier/Tests/Unit` | tests unitaires IVL, VC, SMT, snapshots | tout |
| `src/NuGet/Probatum` | paquet NuGet `Probatum` (§ 13) | compilateur, vérificateur |
| `website` | site Astro et Starlight : landing page et documentation anglaise, publié sur GitHub Pages (§ 13) | — |

Les couches IVL, VcGen et Smt ne connaissent pas Roslyn. Elles doivent pouvoir être testées seules.

### Points d'ancrage dans Roslyn

Garder ce diff aussi petit que possible : il sera rebasé sur chaque version de Roslyn.

| Fichier | Modification |
|---|---|
| `Syntax/SyntaxKind.cs`, `SyntaxKindFacts.cs` | mots-clés **contextuels**, jetons `==>` `<==>` |
| `Syntax/Syntax.xml` | nœuds des clauses, quantificateurs, compréhensions, `calc`, `contracts for`, `type … where` |
| `Parser/Lexer.cs`, `Parser/LanguageParser.cs` | lexing et parsing, derrière `MessageID` + `-features:contracts` |
| `Binder/` | binder des expressions de contrat (`ContractBinder`), contexte ghost, `result`, `old` |
| `BoundTree/BoundNodes.xml` | nœuds liés des contrats et du ghost |
| `Operations/CSharpOperationFactory.cs` | les nœuds des contrats deviennent des `NoneOperation` sans enfants : les analyseurs .NET, actifs par défaut, demandent les opérations de chaque corps |
| `Errors/ErrorCode.cs`, `CSharpResources.resx` | erreurs de **syntaxe et de binding** uniquement |
| `Compiler/MethodCompiler.cs` | appel du vérificateur par méthode, après l'analyse de flux, avant l'emit |
| `Lowering/LocalRewriter/` | effacement du ghost, génération des guards `otherwise` |

Fichiers supplémentaires, avec l'accord de l'utilisateur (20 décembre 2026 : « oui, et au-delà si nécessaire », à condition de les consigner ici) :

| Fichier | Modification |
|---|---|
| `Core/Portable/CommandLine/Feature.cs` | noms des options `-features:` des contrats |
| `CSharpParseOptions.cs` | activation par le flag **ou** par `LangVersion=preview` |
| `CSharpExtensions.cs`, `Syntax/InternalSyntax/SyntaxToken.cs` | plage des jetons de contrat, placée sous celle des autres jetons |
| `Parser/LanguageParser_Patterns.cs`, `Parser/SyntaxParser.cs` | fin de motif avant une clause ; accès à la position du jeton courant |
| `Errors/MessageID.cs`, `Errors/ErrorFacts.cs` | déclaration de la fonctionnalité et de `ContractSyntaxError` |
| `Syntax/SyntaxFacts.cs`, `Syntax/SyntaxNodeExtensions.cs` | positions de type et porteurs de scope dans les nouveaux nœuds |
| `Symbols/Source/ModifierUtils.cs`, `ParameterHelpers.cs`, `SourceMemberContainerSymbol.cs` | modificateurs et membres des contrats, que les symboles ignorent |
| `FlowAnalysis/AbstractFlowPass.cs`, `DefiniteAssignment.cs`, `NullableWalker.cs` | les nœuds des contrats n'ont pas d'effet sur le code compilé |
| `PublicAPI.Unshipped.txt`, `GlobalSuppressions.cs` | API publique des nouveaux nœuds |
| `Microsoft.CodeAnalysis.CSharp.csproj` | référence à `Verifier.Smt` (et, par elle, à `Verifier.VcGen` et `Verifier.Ivl`) |
| `Emitter/Model/NamedTypeSymbolAdapter.cs`, `Lowering/InitializerRewriter.cs` | les membres ghost et leurs initialiseurs ne sont pas émis |
| `Symbols/Source/SourceAssemblySymbol.cs` | attribut qui transporte les contrats |
| `Binder/RefSafetyAnalysis.cs` | portée de la variable `ghost index`, que le code ghost du corps peut lire |
| `Syntax/LookupPosition.cs`, `Compilation/SyntaxTreeSemanticModel.cs` | les instructions et les déclarations des contrats, quand un éditeur interroge le modèle sémantique : sans cela, une exception prive tout le fichier de coloration (`SemanticModelTests`) |
| `Roslyn.slnx` | projets du vérificateur |
| `.github/ISSUE_TEMPLATE/`, `.github/CODEOWNERS` | remplacés : ceux de Roslyn envoient les demandes à Microsoft |
| `.github/workflows/` | ceux de Roslyn supprimés : ils demandent l'infrastructure et les secrets de Microsoft ; la fusion hebdomadaire garde notre `.github` |
| `CSharp/Test/Emit3/Diagnostics/DiagnosticAnalyzerTests.AllInOne.cs` | liste des nouveaux `SyntaxKind`, que le programme de ce test ne contient pas (convention de Roslyn) |

Le code propre aux contrats vit dans des fichiers séparés, que le rebase ne touche pas : `Parser/LanguageParser_Contracts.cs`, `Parser/Lexer_Contracts.cs`, `Syntax/ContractClauseOverloads.cs` (surcharges qui gardent l'API antérieure des nœuds étendus), `Binder/Binder_Contracts.cs`, `Binder/ContractBinder.cs`, `Binder/LocalBinderFactory_Contracts.cs`, `BoundTree/ContractContent.cs`, `Symbols/Synthesized/ContractSymbols.cs`, `Lowering/LocalRewriter/LocalRewriter_Contracts.cs` et le dossier `Verification/`.

Les diagnostics de **preuve** ne passent pas par `ErrorCode` : ils ont leurs propres `DiagnosticDescriptor` (préfixe `FV`), définis dans le code du vérificateur.

## 4. Choix d'encodage imposés

- **Tas** : une map `(Ref, Field) → valeur` par type de champ, un prédicat d'allocation, les tableaux comme `Ref` + index. Un seul encodage : dynamic frames. `invariant`/`owned` sont désucrés avant la traduction.
- **Entiers** : `integer` et les contrats → `Int` SMT. Entiers machine → `Int` + hypothèses de plage + obligations de non-débordement. `unchecked` → arithmétique modulaire exprimée sur `Int` (ou bitvectors si le profilage le justifie ; décision à consigner).
- **`decimal`** : `Real` SMT. Le code compilé applique la fonction `decimal.round` à chaque résultat, les contrats sont exacts (`Scope.IsCompiled`). La fonction n'est pas définie dans le prélude : les axiomes donnent sa monotonie, son erreur maximale et les nombres qu'elle ne change pas.
- **Fonctions pures** : fonctions SMT + axiomes de définition gardés par un **fuel par couches** (2 par défaut). `opaque` = fuel 0 hors `reveal`.
- **seq, set, multiset, map** : axiomatisation propre au projet. Le prélude de Dafny (licence MIT) peut servir de référence de lecture, sans copie aveugle : chaque axiome est compris, documenté et testé.
- **Triggers** : sélection automatique ; aucun axiome du prélude sans trigger explicite.
- **Bonne formation** : vérifiée comme une VC séparée de la correction, pour des messages précis.
- **Solveur** : SMT-LIB2 en texte vers un processus Z3 de version épinglée. Graine fixe, `rlimit` (pas de timeout en temps réel pour décider), une requête par méthode, `push`/`pop` par assertion si utile.

## 5. Jalons

Chaque jalon se termine quand ses critères passent **et** que les tests Roslyn existants concernés restent verts, flag désactivé.

| Jalon | Contenu | Critère d'acceptation |
|---|---|---|
| M0 Infra | fork, branche, flag `-features:contracts`, harnais § 6, CI | le harnais lit les 24 fichiers et rapporte chaque attente ; la compilation Roslyn est inchangée sans le flag |
| M1 Syntaxe | tous les jetons, nœuds et règles de parsing de la spec | les 24 fichiers parsent ; `00` passe entièrement ; `ToFullString()` restitue chaque fichier à l'identique ; tests de parsing incrémental et de récupération d'erreur |
| M2 Binding | `ContractBinder`, ghost, pureté syntaxique, visibilité, périmètre | tous les diagnostics qui ne demandent pas de preuve passent (liste § 7) |
| M3 Chaîne complète sans tas | IVL, passification, WP, SMT, contre-exemples | `01`, `03`, `04`, `16` |
| M4 Fonctions et ghost | fonctions pures, fuel, quantificateurs, triggers, compréhensions, types mathématiques, lemmes, `calc`, sous-types, terminaison | `05`, `06`, `07`, `08`, `09`, `10`, `17` |
| M5 Tas | `modifies`, `reads`, `fresh`, `old`, dynamic frames, puis désucrage de A | `02`, `11`, `13`, puis `12` |
| M6 Langage objet | exceptions, nullabilité, datatypes `closed`, héritage | `14`, `15`, `18`, `19` |
| M7 Frontières | `contracts for`, prélude, `[NotVerified]`, `pure Func`, `foreach` | `20`, `21`, `22`, `23` |
| M8 Emit | effacement ghost, guards `otherwise`, contrats en métadonnées entre assemblies | tests d'exécution : un guard lève l'exception déclarée ; un contrat d'une assembly A est utilisé dans B |
| M9 Durcissement | suites § 8 | toutes les suites § 8 passent |
| M10 `decimal` | arrondi du code, exactitude des contrats | `24` et `Soundness/decimal.cs` |
| M11 Chaînes interpolées | texte opaque et non null, trous évalués | `25` et `Soundness/interpolation.cs` |
| M12 Valeurs nullables | opérateurs, conversions, `??=` | `26` et `Soundness/nullables.cs` |
| M13 `decimal`, suite | `%`, conversions vers les entiers | `24` et `Soundness/decimal-conversions.cs` |
| M14 Fonctions locales | corps inséré à chaque appel | `27` et `Soundness/local-functions.cs` |
| M15 `async` | contrat de la valeur attendue, interférences aux `await` | `28` et `Soundness/async.cs` |
| M16 Virgule flottante | `double` et `float` : arrondi, infinis, NaN | `29`, `Soundness/floating.cs` et `Unit/FloatTests.cs` |
| M17 `Math` | contrats de `Math` et de `MathF` dans le prélude | `30` et `MathContractsTests` |
| M18 Itérateurs | `yield` : suite des éléments, interférences, `foreach` | `31` et `Soundness/iterators.cs` |
| M19 Couverture | valeurs qu'aucun contrat ne décrit (`FV0051`) | `Coverage/coverage.cs` et `CoverageTests.cs` |
| M20 Spans | `Span<T>` et `ReadOnlySpan<T>` : parties de tableaux, cadres par élément | `32` et `Soundness/spans.cs` |
| M21 Unions | `union` de C# 15 : conversions, motifs, exhaustivité, valeur vide refusée, cas disjoints | `33`, `Soundness/unions.cs` et `EmitTests` (autre assembly, `net10.0` avec ses propres déclarations) |

Ordre imposé : M0 → M1 → M2 → M3, puis M4 à M7 dans l'ordre conseillé, M8 et M9 ensuite. Ne pas commencer l'encodage du tas avant que M3 soit stable.

## 6. Harnais d'acceptation

- Compile `src/Verifier/Tests/Cases/` comme **un seul projet**, avec les conditions du README de ce dossier.
- Extrait les attentes des marqueurs `//!` : ensemble de triplets (fichier, ligne, nom, niveau).
- Compare à l'ensemble obtenu : **égalité exacte**. Un diagnostic en trop échoue comme un diagnostic manquant.
- Rapport par fichier et par jalon, lisible en CI.
- Mode `--only <fichier>` et mode `--dump-ivl` / `--dump-smt` pour le débogage.
- Les fichiers d'un jalon futur peuvent être marqués « attendu en échec » dans un manifeste (`expected-failures.txt`) ; un test qui passe alors qu'il est listé fait échouer la CI, pour que le manifeste reste à jour.

## 7. Diagnostics

La liste canonique est le catalogue de la spec. Les noms sont stables ; l'identifiant numérique (`FV0001`…) est attribué en M2 et ajouté au catalogue.

Diagnostics de M2 (sans solveur) : `ResultInVoidMethod`, `ResultIsAmbiguous`, `OldNotAllowedHere`, `UnknownLabel`, `ContractSyntaxError`, `GhostInCompiledCode`, `ImpureCallInContract`, `WriteInPureMethod`, `WriteInGhostContext`, `QuantifierNotCompilable`, `ClosedTypeExtended`, `DecreasesStarNotAllowed`, `ContractTargetNotFound`, `ContractVisibilityViolation`, `MissingContract`, `NotSupportedInVerifiedCode`, `ContractKeywordShadowed`, `AssumeStatement`.

Chaque diagnostic de preuve porte : la position de l'obligation, une position liée (la clause concernée quand l'erreur est au site d'appel), et un contre-exemple traduit en noms de variables source quand le solveur en fournit un.

## 8. Exigences de qualité

1. **Smoke test de cohérence** : insérer `assert false;` à la fin de chaque méthode qui passe, et en tête de chaque boucle ; chaque insertion doit échouer. Sinon, le prélude ou l'encodage est incohérent.
2. **Mutation** : pour chaque méthode qui passe, des mutations automatiques (inverser une comparaison, `+1`, retirer une clause `requires`) doivent faire échouer au moins une mutation sur deux ; chaque mutation qui passe est examinée.
3. **Stabilité** : toute la suite passe avec 5 graines différentes.
4. **Snapshots** : IVL et SMT générés pour 10 exemples clés, comparés en snapshot ; tout changement est relu.
5. **Axiomes** : chaque axiome du prélude a un test qui en a besoin et un commentaire qui le justifie.
6. **Performance** : budget de 10 s par fichier de la suite en CI ; un dépassement est un échec, pas un avertissement.
7. **Non-régression Roslyn** : avec le flag désactivé, les tests Roslyn du compilateur C# (syntaxe, sémantique, emit) passent sans modification.
8. **Parser** : fuzzing du parser étendu (entrées aléatoires, aucune exception, arbre toujours restituable).
9. **Machine** : des programmes tirés au hasard sont exécutés, puis vérifiés. Une assertion que l'exécution contredit, ou une exception, ne doit jamais être prouvée absente.

## 9. Quand la suite d'acceptation semble fausse

Les attentes ont été raisonnées à la main. Si une attente semble fausse :

1. ne pas modifier le test ni affaiblir le vérificateur pour le faire passer ;
2. consigner le cas dans `docs/contracts/TEST-ISSUES.md` : fichier, ligne, attente, résultat obtenu, raisonnement ;
3. demander une décision à l'utilisateur ; la correction du test et, si besoin, de la spec se fait ensuite dans le même commit.

Points déjà identifiés comme fragiles, à examiner en priorité :

- `05` `SumTo` et `10` `SumStep` : arithmétique non linéaire, que Z3 peut ne pas prouver sans aide ;
- `10` `WithoutLemma` : suppose qu'aucun traitement spécial n'évalue les appels sur littéraux (règle v1 : aucun) ;
- `07` : les axiomes de découpage de `sum`, `count`, `min`, `max` doivent suffire aux invariants ;
- `13` `Add` : preuve la plus lourde de la suite (copie de tableau, cadre, `fresh`) ;
- `18` : la terminaison structurelle suppose des records positionnels sans `with` ni setter ; à vérifier sur le modèle de Roslyn.

## 10. Hors périmètre v1

`Memory<T>` et `ref struct` du projet, `unsafe`, concurrence, `dynamic`, réflexion, modules avec raffinement, prédicats à deux états, affectation « such that ». Ces constructions produisent `NotSupportedInVerifiedCode` dans du code vérifié.

## 11. État d'avancement

À tenir à jour par jalon.

| Jalon | État | Notes |
|---|---|---|
| M0 | terminé | CI : `.github/workflows/contracts.yml`, verte sur GitHub (Linux, Windows, macOS) |
| M1 | terminé | `00` passe ; les 24 fichiers parsent et se restituent à l'identique |
| M2 | terminé | tous les diagnostics sans solveur |
| M3 | terminé | `01`, `03`, `04`, `16` |
| M4 | terminé | `05` à `10`, `17` |
| M5 | terminé | `02`, `11`, `12`, `13` |
| M6 | terminé | `14`, `15`, `18`, `19` |
| M7 | terminé | `20` à `23` |
| M8 | terminé | `EmitTests.cs` : guards exécutés, effacement, contrats entre assemblies (références compilées et de projet à projet) |
| M9 | terminé | voir ci-dessous |
| M10 | terminé | `24` : type `decimal` (`+ - * /`, comparaisons, conversions depuis les entiers) |
| M11 | terminé | `25` : chaînes interpolées du code compilé |
| M12 | terminé | `26` : opérateurs et conversions des types valeur nullables |
| M13 | terminé | `24` : `%` et conversions de `decimal` vers les entiers. Les deux attentes `NotSupportedInVerifiedCode` de `24-decimal.cs` sont retirées. `Unit/DecimalTests.cs` compare le reste et la troncature du runtime au calcul exact |
| M14 | terminé | `27` : fonctions locales |
| M15 | terminé | `28` : `async` et `await`. L'attente de `Later`, dans `22-perimetre.cs`, passe de la signature à `Task.Yield()`, qui n'est pas une tâche |
| M16 | terminé | `29` : `double` et `float`. L'attente `NotSupportedInVerifiedCode` de `Float`, dans `limits.cs`, est retirée. `Unit/FloatTests.cs` compare les axiomes au runtime |
| M17 | terminé | `30` : contrats de `Math` et de `MathF`. `MathContractsTests` évalue chaque clause sur le runtime, valeurs limites comprises, et `ProgramGenerator` écrit des appels à ces membres |
| M18 | terminé | `31` : itérateurs. L'attente de `Gen`, dans `22-perimetre.cs`, reste la même, mais la méthode retourne `IEnumerator<int>`, qui n'est pas supporté. `ProgramGenerator` écrit des boucles sur deux itérateurs, dont un qui modifie l'objet qu'il a donné |
| M19 | terminé | `Coverage/coverage.cs` : rapport des valeurs qu'aucun contrat ne décrit (issue n° 15) |
| M20 | terminé | `32` : spans. Un span est un datatype (tableau, début, longueur) ; ses éléments se lisent à travers la `seq` du tableau, pour que les axiomes des séquences relient une partie au tout. Un élément de cadre peut être un span (`Logic.Spans.cs`). `ProgramGenerator` écrit dans des fenêtres qui se chevauchent |
| M21 | terminé | `33` : unions de C# 15 (issue n° 6). Une union est un datatype : un constructeur par cas, qui porte le contenu, et la valeur vide de `default(U)`, que le type exclut comme `string` exclut `null`. Les motifs portent sur le contenu. Sur `net10.0`, le projet déclare lui-même `UnionAttribute` et `IUnion`, et la marque `[Union]` des contrats en métadonnées dit qu'un type d'une autre assembly est une déclaration `union` |

Exigences du § 8 :

| # | Où | Résultat |
|---|---|---|
| 1 | `ProofQualityTests.NoProofComesFromAContradiction` | seules les contradictions voulues par les sources, listées une à une |
| 2 | `MutationTests` | plus des trois quarts des mutations sont refusées ; les autres sont expliquées dans `surviving-mutations.txt`, comparé exactement |
| 3 | `ProofQualityTests.ProofsDoNotDependOnTheSeed` | mêmes résultats avec 5 graines |
| 4 | `SnapshotTests` | IVL et SMT de 10 membres ; `PROBATUM_UPDATE_SNAPSHOTS=1` accepte un changement |
| 5 | `Unit/PreludeTests.cs` | un test par axiome, qui échoue sans lui |
| 6 | `AcceptanceTests.MatchesMarkers` | échec au-delà de 10 s ; mesuré : environ 1 s au plus |
| 7 | suites du compilateur C# | voir « Non-régression » ci-dessous |
| 8 | `ContractParsingTests.Fuzzing`, `FuzzingTests` | jetons aléatoires, puis cas d'acceptation abîmés et compilés de bout en bout ; `PROBATUM_FUZZING=n` allonge la campagne |
| 9 | `DifferentialTests`, `ProgramGenerator` | 300 programmes dans la suite ; `PROBATUM_DIFFERENTIAL=n` donne le nombre de lots de 100, `PROBATUM_DIFFERENTIAL_FIRST=n` le premier. Deux cinquièmes des programmes sont comparés ; les autres lèvent une exception, que le vérificateur doit voir, ou C# les refuse |

**Non-régression Roslyn.** Les dix suites du compilateur C# (Syntax, Semantic, Symbol, IOperation, CSharp15, CSharp16, Emit, Emit2, Emit3, CommandLine) passent, sauf 33 tests qui obtiennent en plus l'avertissement `FV0048`. Ces tests appellent une méthode nommée `assert` et compilent avec `LangVersion=preview`, qui active les contrats (spec, « Ambiguïtés résolues »). Quand `preview` n'active pas les contrats, les 33 tests passent sans modification. La CI les exclut un à un, d'après `src/Verifier/Tests/roslyn-differences.txt`.

**Plateformes.** La CI GitHub fait tourner tout le harnais (acceptation, soundness, emit, mutations, graines, snapshots, fuzzing) sous Linux x64, Windows x64 et macOS arm64, puis installe le paquet dans un projet neuf sur chacun de ces systèmes. Le harnais a aussi été vérifié en local sur macOS arm64 et Linux arm64.

**Analyseurs .NET.** Un projet neuf les fait tourner à chaque build. Ils voient les instructions de la spécification comme des opérations opaques, sans enfants : `EmitTests.AnalyzersSeeTheSpecificationAsOpaqueNodes`, et le test du paquet avec `AnalysisLevel=latest-all`.

## 12. Décisions prises pendant la réalisation

Validées par l'utilisateur le 21 décembre 2026, avec les limites de la v1 de la spec. La spec décrit celles qui se voient dans le langage.

- **Cascade d'erreurs** : une `ModifiesViolation` n'est pas signalée à l'endroit d'un appel dont la précondition ou l'invariant échoue déjà. Le cadre d'un appel interdit n'a pas de sens.
- **Invariants** : une fonction `invariant[C]` et une fonction `owned[C]` par classe. Un paramètre ou un résultat dont le type statique a un invariant est supposé valide quand il n'est pas null, et l'appelant le prouve. `modifies this` désigne l'ensemble possédé ; les objets qui s'y ajoutent doivent être frais.
- **Membres de confiance** : constructeurs des datatypes et accesseurs des propriétés automatiques. Le contrat propre d'un membre n'est jamais visible pendant sa propre vérification (pas de preuve circulaire).
- **Format d'échange** : `ContractSourceAttribute` contient du texte (`contracts for` généré), et non des symboles sérialisés : il se relit avec le parser, et reste lisible dans un désassembleur. Les marques entre crochets ne sont acceptées que dans une référence.
- **Expression en erreur** : une expression que le binder a refusée n'est jamais traduite (`Logic.ThrowIfErroneous`). Elle peut venir du contrat d'un autre membre, ou d'une erreur que celle du parser masque. Trouvé par `FuzzingTests`.
- **Contrat illisible** : un contrat importé qui ne se lie pas rend le membre inutilisable, au lieu d'être ignoré.
- **Égalité des datatypes** : voir la spec. Trouvée par la suite `Soundness/equality.cs`.
- **Postcondition exceptionnelle et invariant** : le corps rétablit l'invariant avant de lever, donc la clause `throws … ensures` le suppose, comme un `ensures`. Le contrat d'un constructeur qui lève ne le suppose pas (l'objet n'est pas rendu). Trouvé par le tutoriel, cas `Shelf` de `14-exceptions.cs`.
- **Portée d'un invariant** : il se lie dans le contexte d'un constructeur sans ses paramètres ; un nom y désigne toujours un membre du type.
- **`decimal`** : accord de l'utilisateur du 21 décembre 2026 sur `decimal` avant `double`, sur l'arithmétique exacte des contrats et sur le retrait de l'attente `NotSupportedInVerifiedCode` de `limits.cs`. Un seul symbole d'arrondi suffit pour les quatre opérateurs : `Unit/DecimalTests.cs` compare le runtime à sa définition exacte, et une campagne de 48 millions d'opérations n'a trouvé aucun écart. L'exactitude passe par un entier témoin (`decimal.of_int`) : la formulation avec `is_int` dépasse le `rlimit`.
- **Valeurs ghost et types** : une valeur ghost donnée à un paramètre, ou retournée, est vérifiée contre l'intervalle de son type, quelle que soit la forme de l'expression. Avant, seule une opération directe l'était : une variable `ghost int` hors de l'intervalle rendait `false` prouvable à travers un lemme. Trouvé pendant M10, cas `GhostArguments` de `Soundness/arithmetic.cs`.
- **Chaînes interpolées** : accord de l'utilisateur du 21 décembre 2026 sur le texte opaque et sur les types des trous, donc sur le retrait de l'attente `NotSupportedInVerifiedCode` de `limits.cs`. Chaque évaluation est un `havoc` suivi de « non null », et non une fonction des trous : le texte dépend de la culture courante, hors du tas. C'est pourquoi elles sont refusées dans les clauses et les membres `pure`. Un `DefaultInterpolatedStringHandler` déclaré par le projet est refusé, parce que le compilateur l'utiliserait.
- **Conversions des valeurs nullables** : jusqu'à la 1.2.0, `(byte?)x`, et `(byte)n` ou `(byte?)n` pour un `int? n`, n'avaient pas d'obligation de débordement : un `byte` pouvait contenir 1000, et `false` était prouvable. Trouvé pendant M12, cas `Narrow` de `Soundness/nullables.cs`. Une conversion porte maintenant toujours sur le contenu.
- **Fonctions locales** : le corps est inséré à chaque appel (`EvaluateLocalCall`), au lieu d'une vérification modulaire. Les captures n'ont alors besoin ni d'un contrat ni d'un `modifies` sur des variables. Un bloc traduit plusieurs fois (fonction locale, `finally`, `catch`) passe par `VisitCopy`, qui donne des étiquettes neuves à chaque copie : jusqu'à la 1.2.0, une boucle dans un `finally` faisait planter le compilateur.
- **`async`** : un `await` remplace le tas par un tas quelconque (`Suspend`) deux fois : pendant la tâche, puis entre sa fin et la suite de l'appelant. Aucun cadre ne limite l'autre code, parce que rien ne dit qui partage un objet, et aucun invariant de classe n'est supposé après : un membre vérifié peut quitter un objet atteint par un champ sans rétablir son invariant. En tête d'une boucle, un membre `async` ne suppose l'état du début de la boucle que si elle ne contient pas d'`await`. Une méthode vérifiée qui retourne une tâche doit être `async`, sinon la tâche pourrait contenir une exception non déclarée.
- **`double` et `float`** : une sorte à part (`Floating`), et non `Real`, qui est celle de `decimal`, ni la théorie des flottants de Z3, trop lente pour des preuves de bornes. Une valeur a un genre (nombre, infini, NaN) et un nombre ; `float.round` donne le nombre de 53 ou 24 bits le plus proche. L'arithmétique est la même dans les contrats, sinon `ensures result == a + b` serait faux pour `=> a + b`, même entre deux petits nombres. Deux zéros de signes opposés sont une seule valeur : c'est pourquoi la division par zéro est refusée. Les noms des sortes du prélude sont réservés : avant, un record nommé `Ref` arrêtait le solveur.
- **Conversions des tuples** : jusqu'à la 1.2.0, `((byte, byte))t`, pour un `(int, int) t`, n'avait pas d'obligation et gardait la valeur. Trouvé pendant M16, `Soundness/tuple-conversions.cs`. La conversion porte maintenant sur chaque composante.
- **Composantes des tuples** : jusqu'à la 1.5.0, un tuple passé en argument, affecté ou retourné n'avait d'obligation que sur lui-même, alors que les faits d'un paramètre `(string, int)` supposent sa première composante non nulle (non vide pour une union) : `TS((s, 1))`, pour un `string? s`, rendait `p.Item1 != null` prouvable. Issue n° 29, `Soundness/tuple-conversions.cs`. `CheckValue` vérifie maintenant chaque composante contre le type de son élément, celles d'un tuple littéral sur leur propre nœud.
- **Valeur par défaut d'un paramètre de type** : accord de l'utilisateur du 22 décembre 2026 sur cet encodage. Jusqu'à la 1.5.0, une valeur de type `T` n'avait aucune obligation dans la méthode générique, alors que l'appelant suppose les faits du type substitué : `static T Make<T>() => default!;` rendait `Make<string>() != null` prouvable, et de même `Make<Rsi>() is not null` pour une union, `default(T)` d'un `T : struct` et les éléments de `new T[n]`. Issue n° 30, `Soundness/generic-default.cs`. Un paramètre de type non annoté est maintenant non nullable : il exclut une valeur `null[T]`, opaque comme `T`, qui est `null` pour `string`, la valeur vide pour une union et une valeur hors du type pour `int` ou `string?`. Un paramètre `T` ne la vaut pas, une valeur donnée comme `T` est prouvée différente, avec les diagnostics de `null`. Rien ne la relie à `default(T)`, qui est donc refusé là où un `T` est attendu. Un champ de type `T` en a le fait dans les membres du type générique, qui seuls le lisent avec la sorte de `T`. Elle ne sert qu'à ces faits : `x is null` porte sur la valeur vue par le code et reste refusé. Comme `null!` pour un `out string`, `value = default!` pour un `out T` est refusé, sauf là où `[MaybeNull]` ou `[MaybeNullWhen]` l'autorise (issue n° 36, ci-dessous). Le même changement refuse `new (string, int)[n]` avec `n > 0`, dont les éléments contiennent `null` (`Soundness/tuple-conversions.cs`).
- **Attributs de flux des nullables** : issue n° 36, suite de la n° 30. `[AllowNull]`, `[MaybeNull]` et `[MaybeNullWhen(b)]` sont lus sur les paramètres et les résultats (spec, « Attributs de flux » : accord de l'utilisateur du 22 décembre 2026 sur cet encodage). `bool TryGet([MaybeNullWhen(false)] out T value) { value = default!; return false; }` est de nouveau prouvé, pour `T` comme pour `string`. Encodage : le paramètre a le type annoté dans le corps (`ContractManager.GetVariableType`), l'appelant suppose le type annoté (`GetInputType`, `GetOutputType`, `GetResultType`), et `[MaybeNullWhen(b)]` donne au retour le fait `résultat != b ==> valeur != null[T]`, prouvé par le membre et supposé par l'appelant. Aucun axiome ni `assume` nouveau. Le `!` n'est dispensé que pour une valeur affectée directement à un tel emplacement. Une redéfinition combine ses attributs avec ceux des membres qu'elle remplace (union pour `AllowNull`, intersection pour `MaybeNull`), sans quoi une implémentation `[MaybeNullWhen(false)]` d'une interface qui ne l'a pas rendrait `null` à un appelant qui le suppose non nul. `Soundness/nullable-flow-attributes.cs`.
- **Déréférencement d'un paramètre de type** : issue n° 35, suite de la n° 30 (spec, « Paramètres de type » : accord de l'utilisateur du 22 décembre 2026 sur ces deux règles). Jusqu'à la 1.5.0, `x.ToString()` sur un `T x` n'avait aucune obligation : `CheckNotNull` lisait `GetNull(T)`, qui ne rend rien pour un paramètre de type, et `S<string?>(null)` levait une `NullReferenceException` dans un membre prouvé. `null[T]` ne peut pas servir tel quel : c'est la valeur que l'argument de type exclut, pas le `null` du runtime, et un argument `string?` n'exclut rien. Choix (approche 1 de l'issue) : le déréférencement est refusé (`NotSupportedInVerifiedCode`) sauf si les contraintes excluent `null` (`TypeParameterSymbol.IsNotNullable`), et il prouve alors la valeur différente de `null[T]` (`NullDereference`), ce qui couvre `[AllowNull] T` et `T?`. Ce n'est juste que si l'argument de type exclut lui-même `null` : C# ne fait qu'avertir (CS8714, CS8634, CS8631) pour `NotNull<string?>`, donc `CheckCall` refuse un argument de type qui peut être `null` à la place d'un paramètre de type dont les contraintes l'excluent, pour la méthode et ses types englobants. Un `T : struct` n'est jamais `null` et n'a pas d'obligation. Aucun axiome ni `assume` nouveau. L'autre approche, une seconde constante pour le `null` du runtime reliée à l'argument de type à chaque appel, reste possible si le refus d'un `T` sans contrainte gêne. `Soundness/generic-dereference.cs`.
- **Implémentations statiques et héritées** : issue n° 39. Jusqu'à la 1.5.0, `GetBaseMethods` s'arrêtait pour une méthode `static`, et ne cherchait que les membres d'interface que le type de la méthode implémente lui-même. Une méthode `static` qui implémente un membre `static abstract`, et un membre hérité d'une classe de base qui implémente l'interface pour la classe dérivée (`class B : A, I`), n'étaient vérifiés que contre leur propre contrat, alors que `T.S()` et `p.M()` supposaient celui de l'interface : `false` était prouvable. Les membres statiques des interfaces sont maintenant des membres de base, et `CheckType` refuse le second cas (`FindInheritedImplementation`) plutôt que de comparer deux contrats (spec, « Héritage et interfaces » : accord de l'utilisateur du 22 décembre 2026 sur ces deux règles). `Soundness/inherited-implementations.cs`.
- **Vue nullable d'un type générique** : issue n° 43, suite de la n° 30 et de la n° 35. Jusqu'à la 1.5.0, un `Cell<string>` passé à un paramètre `Cell<string?>` n'avait aucune obligation : C# ne fait qu'avertir (CS8620), et Roslyn ne garde pas de nœud de conversion pour une identité qui ne change que la nullabilité. Par cette vue, `c.Value = null` n'a rien à prouver, alors que les membres de `Cell<T>`, vérifiés une fois, supposent un champ `T` différent de `null[T]` : `Bad("a")` levait une `NullReferenceException` dans un membre prouvé. Choix (approche 1 de l'issue) : `CheckNullableView` refuse (`NotSupportedInVerifiedCode`) une valeur dont le type se convertit implicitement vers celui de sa destination quand la nullabilité est ignorée, et pas quand elle compte (`Conversions.WithNullability`) ; c'est le critère des avertissements CS8619 et CS8620, qui laisse passer la covariance d'un paramètre `out`, sans écriture possible. Le contrôle est fait par `CheckValue` (arguments, receveur d'une méthode d'extension compris, affectations, retours), par `CheckConversion` (conversions explicites, `foreach`), par `EvaluateDeconstruction` pour chaque composante d'un tuple déconstruit, par `CheckCall` dans l'autre sens pour un argument `ref` ou `out`, et par `CheckBranchViews` pour les branches d'une conditionnelle, d'un `switch` ou d'un `??` et les composantes d'un tuple littéral, qui n'ont pas de nœud de conversion : chacune est comparée au type de l'expression, où que celle-ci aille (un receveur `(b ? c : n).Value` compris). Aucun axiome ni `assume` nouveau. L'approche 2, l'obligation du `T` d'origine sur une écriture, demandait de suivre le vrai argument de type de chaque objet. Restent ouverts, hors de l'issue : la covariance de nullabilité des tableaux (`string[]` vers `string?[]`, que C# accepte sans avertir), une conversion descendante ou un test de type vers une vue nullable (`(Cell<string?>)s` pour un `ISupply<string?> s`, `o is Cell<string?> v`), un argument de type qui ne satisfait une contrainte qu'en ignorant la nullabilité (`T : IStore<string?>` avec `Cell<string>`, CS8631) et un argument de type *oblivious* (`Cell<string~>`), compatible avec les deux nullabilités pour Roslyn. `Soundness/generic-variance.cs`.
- **Annotations d'une implémentation** : issue n° 47, même famille que les n° 36 et 39. Jusqu'à la 1.5.0, le vérificateur lisait l'annotation `?` de la signature du membre lui-même : `string? Name() => null`, qui implémente `string Name()`, n'avait rien à prouver, et `void Take(string s)`, qui implémente `void Take(string? s)`, supposait `s` non null, alors que l'appelant par l'interface suppose l'inverse. C# ne fait qu'avertir (CS8764 à CS8767). Choix (approche A de l'issue) : les annotations se combinent comme les attributs de flux de la n° 36. Le résultat d'une redéfinition ou d'une implémentation exclut `null` dès qu'un des membres qu'elle remplace l'exclut (`ContractManager.GetResultType`, pour la valeur d'une tâche comme pour un résultat) ; un paramètre dont le type admet `null` dans un membre remplacé compte comme `[AllowNull]` (et `[MaybeNull]` pour un `ref` ou un `out`) dans `GetNullFlow`, donc pour `GetInputType` et `GetVariableType`. La règle vaut pour l'annotation `T?` d'un paramètre de type, que `Logic.IsNonNullable` traite comme celle de `string?`. Aucun axiome ni `assume` nouveau. Un appel direct à l'implémentation suppose aussi le résultat non nul, comme il suppose les `ensures` hérités (`GetEffectiveContract`). Restent ouverts, hors de l'issue : les annotations des arguments de type (`List<string?>`, les éléments d'un itérateur), et le paramètre `out` (ou `ref`) dont l'annotation rend `null` là où le membre remplacé l'exclut (`out string? s` pour `out string s`), que `CheckNullFlowOnExit` ne vérifie pas. `Soundness/nullable-implementations.cs`.
- **Motifs `not`** : jusqu'à la 1.2.0, `x is not P` avait le sens de `x is P`. `BoundIsPatternExpression.Pattern` contient déjà le `not`, et `IsNegated` ne concerne que l'arbre de décision. Trouvé pendant M16, `Soundness/negated-patterns.cs`.
- **Couverture des contrats** : accord de l'utilisateur du 21 décembre 2026 sur `FV0051`. Une valeur suivie est une variable `.source.N` de l'IVL, donc la traduction normale ne change pas : `CoverageTests.ProofsAreTheSameWithTheReport` compare tous les scripts. La seconde exécution ne pose que les questions des contrats et de leurs étapes. Le noyau (*unsat core*) que donne Z3 contient souvent des faits inutiles, et `smt.core.minimize` ne les retire pas : `SmtSolver.GetCore` essaie de retirer chaque fait, avec une petite limite de ressources. Limite connue : nommer les valeurs gêne l'arithmétique non linéaire, et certains membres prouvés ont alors un résultat inconnu, signalé. Mesuré sur la démo des indicateurs boursiers (54 membres) : 19 s sans l'option, 29 s avec elle, 2 résultats inconnus.
- **Page de la couverture** : `src/Verifier/coverage-report.cs`, un script du paquet comme `restore-solver.cs`, écrit la page à partir des fichiers JSON du compilateur (issue n° 16). Elle n'a ni script ni accès au réseau, et sa politique CSP les interdit. `Probatum.Coverage.targets` sert au paquet et au dépôt. La page est une sortie de `CoreCompile` : sans elle, un projet à jour est recompilé. Un fichier JSON plus ancien que la dernière page vient d'un membre supprimé, et le script l'efface. `CoveragePageTests` lit la page d'un petit projet.
- **Boucles imbriquées** : jusqu'à la 1.3.0, le corps d'une boucle placée dans une autre, et la suite de l'itération, n'étaient pas vérifiés. `LoopCutter` cherchait les blocs d'où l'on peut revenir à la tête, et passait par la boucle extérieure : l'arc qui entre dans la boucle intérieure était pris pour un retour, et coupé. Un arc de retour est maintenant celui dont l'origine n'est atteinte que par la tête. Trouvé par `DifferentialTests`, `Soundness/nested-loops.cs` et `VcGeneratorTests.BodyOfTheInnerLoopIsVerified`. Aucun cas d'acceptation n'attendait une erreur dans une boucle imbriquée, et le test de cohérence (exigence 1) n'insérait `assert false` qu'à la fin des méthodes ; il le fait maintenant aussi en tête des boucles.
- **Variables de motif** : quand le test échoue, la variable reste inconnue. Jusqu'à la 1.3.0, elle recevait la valeur testée, et une boucle supposait ensuite qu'elle avait le type du motif : `false` était prouvable. Trouvé par `DifferentialTests`, `Soundness/patterns.cs`.
- **Contrats de `Math`** : dans le prélude, et non dans un package séparé, parce que leur sens ne dépend pas de la version de la BCL. Un contrat du projet ou d'un package remplace celui du prélude (`OutOfBandMember.IsDefault`) : les projets qui décrivaient `Math` eux-mêmes, comme `20`, se vérifient comme avant.
- **Comparaison des tuples** : `(a, 1) == (b, 1)` utilise l'opérateur de chaque composant. Jusqu'à la 1.4.0, celui d'une classe était ignoré et les références comparées. `CompareTuples` suit maintenant `TupleBinaryOperatorInfo`, ce que fait aussi le code compilé, et accepte les variables comme les littéraux. Cas `OperatorOfAComponent` de `Soundness/implicit-conversions.cs`.
- **Itérateurs** : `result` est la suite entière, connue de l'appelant dès le début de la boucle (`EmitCall`, `_enumerated`). C'est juste parce que l'itérateur est prouvé pour tout appelant (`Suspend` à chaque `yield return`), se termine et ne lève rien : la suite que l'appelant verrait en continuant existe toujours. D'où le refus de `throws` et de `decreases *` (`GetIteratorLimit`). Les `ensures` sont supposés dans un tas de fin d'itération, puis l'appelant reprend le sien. `Advance` oublie, avant chaque élément et avant la sortie, l'état des objets plus récents que l'appel. La marque `[Iterator]` des contrats en métadonnées dit qu'une méthode est un itérateur, ce que les assemblies de référence ne disent pas.
- **Accord sur la spec** : l'utilisateur a validé le 21 décembre 2026 les trois règles ajoutées ce jour-là (appels `pure` dans un invariant, `ensures (result is T)` entre parenthèses avant un corps de bloc, invariant supposé dans `throws … ensures`).
- **Unions** : accord de l'utilisateur du 21 décembre 2026 (issue n° 6) : le type d'une union veut dire « non vide », comme `string` veut dire « non null » ; supposé pour un paramètre, prouvé là où une valeur est créée, avec les diagnostics de `null`. L'autre choix, la valeur vide possible partout, demandait `requires u is not null` sur chaque méthode. Les cas doivent être disjoints, parce qu'un motif teste le type du contenu et non le cas qui a construit l'union. Jusqu'ici, un motif d'union sur un type `[Union]` personnalisé (une classe) était traduit comme un test du type de l'objet lui-même, et non de son contenu : il est maintenant refusé (`Soundness/unions.cs`). Décision de l'utilisateur du 22 décembre 2026 sur `net10.0` : pas d'assembly de compatibilité. `Probatum.Contracts` ne contient pas `UnionAttribute` ni `IUnion` : une copie publique entre en conflit (`CS0433`) avec celle de `net11.0` dès qu'un source nomme le type, et Roslyn ignore une copie `internal`. Sur `net10.0`, le projet déclare les deux types, comme C# le demande pour tout type du compilateur absent du framework (`EmitTests.UnionsVerifyOnNet10WithTheirDeclarations`).
- **Solveur** : `-features:contractsSolverPath=…`, puis `PROBATUM_SOLVER`, puis `z3` dans le `PATH`. Une autre version que celle épinglée est refusée (`SolverNotAvailable`).

## 13. Mise en ligne

Le dépôt public `Atypical-Consulting/Probatum` est un fork de `dotnet/roslyn` (accord de l'utilisateur du 21 décembre 2026) : un clone partiel ne peut pas pousser tout l'historique de Roslyn vers un dépôt neuf, alors qu'un fork le partage. Au premier push :

Fait le 21 décembre 2026 : workflows de Roslyn désactivés puis supprimés, *Private vulnerability reporting* activé, bannière en *social preview*, premier passage de `contracts.yml` vert sur Linux, Windows et macOS (un test de Roslyn dépendant de la taille de pile exclu, `roslyn-differences.txt`), policy *Trusted Publishing* « Probatum (release-please) » créée sur nuget.org (propriétaire `atypical`, paquets `Probatum*`), secret `NUGET_USER`.

### Paquet, releases et synchronisation

- **Paquet** `src/NuGet/Probatum` : même disposition que `Microsoft.Net.Compilers.Toolset` (compilateur du SDK et de Visual Studio remplacé), plus le vérificateur, `Probatum.Contracts`, les cibles `VerifyContracts` et le script du solveur, qui installe Z3 dans le cache de l'utilisateur au premier build. `.github/scripts/smoke-package.sh` l'essaie dans un projet neuf, à chaque push et avant chaque publication.
- **Releases** : release-please (`release-please-config.json`) sur `features/contracts`, version du paquet indépendante de celle de Roslyn. `bootstrap-sha` est le commit de départ du fork ; la première release est 1.0.0 par le pied de commit `Release-As: 1.0.0`, qui ne vaut que pour elle. 1.0.0 est publiée sur nuget.org le 21 décembre 2026 (Trusted Publishing) ; chaque publication demande l'accord de l'utilisateur, qui fusionne la PR de release.
- **Roslyn** : `sync-roslyn.yml`, chaque lundi, fusionne `dotnet/roslyn@main` (`deps(roslyn): …`), lance tout `contracts.yml` sur la fusion et n'avance la branche (fast-forward) que si tout passe ; sinon une issue `sync`. La fusion garde notre `.github` : le jeton des Actions ne peut pas pousser un changement de workflow (vérifié), et aucun workflow de Roslyn ne revient.
- **Agents** : le dépôt est aussi une marketplace de plugins Claude Code (`.claude-plugin/marketplace.json`) ; le plugin `plugins/probatum` porte quatre skills (installation, écriture des contrats, correction d'une preuve sans l'affaiblir, lacunes des contrats). `plugins/evals/probatum-coverage` contient les projets d'essai du quatrième, hors du plugin installé. Sa version suit celle du paquet (`extra-files` de release-please). Le site publie `llms.txt` et `llms-full.txt`, générés depuis la documentation.

### Site

- `website/` : Astro et Starlight, publié par `pages.yml` sur https://atypical-consulting.github.io/Probatum/ à chaque push qui touche le site. La documentation (`src/content/docs`) est en anglais, comme le site ; la spec en français reste la source de vérité, et un écart entre les deux est un bug de la documentation.
- La documentation a un tutoriel en huit leçons (`tutorial/`), dont chaque extrait et chaque sortie viennent d'un vrai build.
- La landing page (`src/pages/index.astro`) est construite avec le skill scroll-craft, dont le moteur est copié sans modification dans `public/scrollcraft` (MIT). Les photos du hero sont générées avec Higgsfield, à la demande de l'utilisateur. Le message d'erreur et le contre-exemple affichés sont ceux que le compilateur produit vraiment sur `samples/Bank` avec `-p:Bug=true` : à mettre à jour s'ils changent.
