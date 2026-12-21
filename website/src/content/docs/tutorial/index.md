---
title: "Tutorial: a lending library"
description: A course in eight lessons that builds a small lending library in C#, proved by the compiler step by step.
sidebar:
  order: 0
  label: Overview
---

This tutorial builds one program, a small lending library, in eight lessons. Each lesson adds a piece of the program and one idea of the language. You write the code, build it, then break it on purpose, read the error and its counterexample, and fix it.

[Your first proof](/Probatum/start/first-proof/) shows the whole cycle on one page. This tutorial goes slower and further: by the end, you will have used every main construct of Probatum on code that fits together.

## What you build

The library lends copies of book titles to members:

- **Fees** compute how late a book is and how much the member owes, without overflow.
- **Overdue** counts the loans that are overdue, with a loop.
- **Title** tracks the copies of a book, the copies on loan and, as ghost state, who holds them.
- **Ledger** adds up fines, with a recursive function and a lemma.
- **CopyState** describes the state of one copy with a closed record.
- **Desk** and **Program** use all of it, from verified and from unverified code.

Every code block and every compiler output in these pages comes from a real build of the project.

## The lessons

1. [A first contract](/Probatum/tutorial/first-contract/): `requires`, `ensures`, and what a caller has to prove.
2. [Arithmetic without overflow](/Probatum/tutorial/overflow/): `int` arithmetic is checked, and contracts are mathematical.
3. [Loops](/Probatum/tutorial/loops/): loop invariants, `count`, and `decreases`.
4. [A class with an invariant](/Probatum/tutorial/class-invariant/): `invariant`, `pure` properties, `modifies` and `old`, and aliasing.
5. [Ghost state](/Probatum/tutorial/ghost-state/): a `ghost multiset` that records who holds each copy.
6. [Pure functions and lemmas](/Probatum/tutorial/lemmas/): a recursive function, a proof by induction, and `calc`.
7. [Datatypes](/Probatum/tutorial/datatypes/): a `closed` record hierarchy and pattern matching.
8. [Exceptions and unverified callers](/Probatum/tutorial/exceptions/): `throws`, `otherwise`, and code that is not verified.

## Before you start

You need:

- the .NET 10 SDK;
- the [Probatum package](https://www.nuget.org/packages/Probatum) (see [Installation](/Probatum/start/installation/));
- an editor. The build is the only tool that matters: every proof runs during `dotnet build`.

The lessons build on each other, so do them in order. Each one ends with the state of the project that the next one starts from.

[Start with lesson 1](/Probatum/tutorial/first-contract/).
