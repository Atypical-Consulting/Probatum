import type { APIRoute } from 'astro';
import { HEADER, sections, url } from '../lib/llms';

export const GET: APIRoute = async () => {
  let out = HEADER + `\nThe full text of the documentation, in one file: https://atypical-consulting.github.io/Probatum/llms-full.txt\n`;
  for (const s of await sections()) {
    out += `\n## ${s.label}\n\n`;
    for (const e of s.pages) out += `- [${e.data.title}](${url(e)})${e.data.description ? `: ${e.data.description}` : ''}\n`;
  }
  return new Response(out, { headers: { 'Content-Type': 'text/plain; charset=utf-8' } });
};
