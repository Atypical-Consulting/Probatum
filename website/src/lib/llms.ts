import { getCollection, type CollectionEntry } from 'astro:content';

// The sections of llms.txt, in the order of the sidebar.
export const SECTIONS = [
  ['start', 'Start here'],
  ['tutorial', 'Tutorial'],
  ['language', 'The language'],
  ['guides', 'Guides'],
  ['reference', 'Reference'],
] as const;

export const SITE = 'https://atypical-consulting.github.io/Probatum/';

export const HEADER = `# Probatum

> Probatum is a fork of the Roslyn C# compiler that adds contracts (requires, ensures, invariant, modifies, decreases, ghost code, lemmas) to C# and proves them at build time with the Z3 SMT solver, in the spirit of Dafny. A failed proof is a build error (FVxxxx) with a counterexample. It ships as the NuGet package \`Probatum\`; \`<VerifyContracts>true</VerifyContracts>\` turns the proofs on.

- Source code, specification and acceptance suite: https://github.com/Atypical-Consulting/Probatum
- NuGet package: https://www.nuget.org/packages/Probatum
- Claude Code plugin with Probatum skills: \`/plugin marketplace add Atypical-Consulting/Probatum\`, then \`/plugin install probatum@probatum\`
`;

export async function sections() {
  const docs = await getCollection('docs', (e: CollectionEntry<'docs'>) => e.id.includes('/'));
  const order = (e: CollectionEntry<'docs'>) => e.data.sidebar?.order ?? 999;
  return SECTIONS.map(([dir, label]) => ({
    label,
    pages: docs
      .filter((e) => e.id.startsWith(`${dir}/`))
      .sort((a, b) => order(a) - order(b) || a.data.title.localeCompare(b.data.title)),
  })).filter((s) => s.pages.length);
}

export const url = (e: CollectionEntry<'docs'>) => `${SITE}${e.id.replace(/\/index$/, '')}/`;
