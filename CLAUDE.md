# CLAUDE.md — fork de Roslyn avec vérificateur formel

Ce dépôt est un fork de `dotnet/roslyn` qui ajoute à C# des contrats et un vérificateur formel (parité Dafny). S'il existait déjà un `CLAUDE.md` ou un `AGENTS.md` dans le dépôt, ce fichier le complète.

## À lire avant toute tâche

1. `docs/contracts/HANDOFF.md` : architecture, jalons, exigences de qualité, état d'avancement.
2. `docs/contracts/SPEC.md` : spécification du langage. **Source de vérité.**
3. `src/Verifier/Tests/Cases/README.md` : conventions de la suite d'acceptation.

Toujours repartir du jalon en cours indiqué dans la section « État d'avancement » du handoff.

## Règles non négociables

- **Soundness d'abord.** Ne jamais faire passer un test en affaiblissant une vérification, en ajoutant un `assume` ou un axiome non justifié, ou en traitant un `unknown`/timeout du solveur comme un succès.
- **La spec fait foi.** Un comportement qui s'en écarte est un bug, ou une modification de spec qui demande l'accord de l'utilisateur. Une modification de spec acceptée se fait dans le même commit que le code et les tests concernés.
- **Ne jamais modifier une attente `//!` sans accord.** Une attente qui paraît fausse est consignée dans `docs/contracts/TEST-ISSUES.md`, puis soumise à l'utilisateur (handoff § 9).
- **Diff Roslyn minimal.** Ne toucher que les points d'ancrage listés dans le handoff § 3. Tout autre fichier de Roslyn à modifier : demander d'abord.
- **Tout derrière le flag.** Sans `-features:contracts` (ou `LangVersion=preview`), le compilateur se comporte exactement comme Roslyn d'origine.
- **Déterminisme.** Même entrée, même sortie : graine solveur fixe, `rlimit`, ordres d'itération stables (pas de `HashSet` non ordonné dans la génération).

## Commandes

```bash
./restore.sh                                              # première fois
dotnet run --file src/Verifier/restore-solver.cs          # solveur épinglé, dans artifacts/z3
dotnet build src/Compilers/CSharp/csc/AnyCpu -f net10.0   # le compilateur
dotnet test src/Verifier/Tests/Harness                    # acceptation, soundness, emit, suites du handoff § 8
dotnet test src/Verifier/Tests/Unit                       # tests unitaires du vérificateur
dotnet test src/Compilers/CSharp/Test/Syntax -f net10.0   # non-régression du parser Roslyn
dotnet run --project samples/Bank                         # un projet réel, prouvé puis exécuté

# Rapport du harnais, pour un cas ou un dossier, avec les étapes de la traduction
dotnet run --project src/Verifier/Tests/Harness -- --report --only 04 --dump-ivl /tmp/ivl --dump-smt /tmp/smt

# Après une modification de Syntax.xml ou BoundNodes.xml
dotnet run --file eng/generate-compiler-code.cs
```

Le build et les tests complets de Roslyn sont longs : lancer les projets de test ciblés pendant le développement, la suite complète avant de clore un jalon.

## Conventions

- Code, identifiants, commentaires et messages de commit en **anglais** ; documentation du projet (`docs/contracts/`) en **français**.
- Respecter le `.editorconfig` et le style de Roslyn dans les fichiers Roslyn.
- Les couches `Verifier.Ivl`, `Verifier.VcGen`, `Verifier.Smt` ne référencent pas Roslyn.
- Un nouveau diagnostic : nom ajouté au catalogue de la spec, au moins un test positif et un test négatif.
- Un nouvel axiome du prélude : commentaire de justification et test qui en dépend.

## Méthode de travail

1. Lire la section de spec et les fichiers de test du jalon.
2. Écrire ou activer les tests (unitaires + manifeste `expected-failures.txt`).
3. Implémenter par petites étapes vérifiables.
4. Lancer le harnais, puis les tests Roslyn concernés.
5. Mettre à jour l'état d'avancement du handoff.
6. Commit sur la branche `features/contracts`, un sujet par commit. Ne pas pousser sans accord.

## S'arrêter et demander

- la spec est ambiguë ou contradictoire pour le cas en cours ;
- une attente de test semble fausse ;
- un changement touche Roslyn hors des points d'ancrage ;
- une preuve est instable selon la graine ou proche du `rlimit` ;
- un choix d'encodage n'est pas tranché par le handoff § 4.
