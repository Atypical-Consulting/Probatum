---
title: Working with AI agents
description: Give a coding agent what it needs to write contracts Probatum can prove, with the Claude Code plugin and the llms.txt files of this site.
sidebar:
  order: 3
---

An agent that writes C# does not know the contract syntax of Probatum, and it may be tempted to make a failed proof pass by weakening it. Two things fix that.

## The Claude Code plugin

The repository is also a plugin marketplace. In Claude Code:

```text
/plugin marketplace add Atypical-Consulting/Probatum
/plugin install probatum@probatum
```

The plugin adds three skills, which the agent loads when the task calls for them:

| Skill | Loaded when |
|---|---|
| `probatum-setup` | adding the package, turning on the proofs, caching the solver in CI, adopting Probatum in an existing project |
| `probatum-contracts` | writing or reviewing contracts, loop invariants, ghost code, lemmas, datatypes |
| `probatum-fix-proof` | a build fails with an `FVxxxx` error or a counterexample |

`probatum-fix-proof` puts one rule first: the agent does not add `assume`, weaken an `ensures` or an invariant, or mark code `[NotVerified]` to hide a failure, unless you ask it to. A solver timeout is reported as a failure, never as a success.

## llms.txt

For other agents, this site publishes two plain-text files:

- [`llms.txt`](https://atypical-consulting.github.io/Probatum/llms.txt): an index of every page with its summary.
- [`llms-full.txt`](https://atypical-consulting.github.io/Probatum/llms-full.txt): the whole documentation in one file, to paste into a context window.
