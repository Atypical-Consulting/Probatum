## Summary

<!-- What this change does, and why. -->

## Checklist

- [ ] No check is weaker, and no `assume` or axiom is added without justification
- [ ] The specification (`docs/contracts/SPEC.md`) describes the behavior, and no `//!` expectation has changed without agreement
- [ ] Tests added or updated: `dotnet test src/Verifier/Tests/Unit` and `dotnet test src/Verifier/Tests/Harness` pass
- [ ] A new diagnostic has a positive and a negative test; a new axiom has a test that depends on it
- [ ] Every change of a file of Roslyn is listed in `docs/contracts/HANDOFF.md`, section 3
