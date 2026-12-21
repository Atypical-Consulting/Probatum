# Security policy

## Supported versions

Probatum is experimental and publishes no package. Only the latest commit of the default branch receives fixes.

## Report a vulnerability

**Do not open a public issue for a vulnerability.** Use the
[private report of GitHub](https://github.com/Atypical-Consulting/Probatum/security/advisories/new), with:

- the impact, and the smallest program or project that shows it;
- the commit of Probatum, the version of the .NET SDK and the operating system.

We aim to answer within 7 days. A vulnerability that the original compiler also has must be reported to Microsoft, as the
[policy of Roslyn](../SECURITY.md) explains.

## What to expect from a proof

- **A wrong proof is a bug, not a vulnerability**, unless you can use it to attack a program that relies on it. Report it publicly as a
  soundness bug in the first case, privately in the second one.
- A proof relies on what the source asks to trust: `assume`, `[NotVerified]` and the `contracts for` blocks, including the ones of the
  referenced assemblies. Review them like any other code.
- The compiler runs the solver that `ProbatumSolverPath`, `PROBATUM_SOLVER` or the `PATH` gives, with your rights. When none is given,
  the package downloads the pinned version of Z3 from its GitHub releases and checks its SHA-256 hash. The compiler itself only checks
  the version number of the solver.
- The package is published from this repository by GitHub Actions, through the Trusted Publishing of nuget.org: no API key is stored.
- Building a project runs its MSBuild files. Do not build a project that you do not trust.
