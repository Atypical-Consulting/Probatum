import type { APIRoute } from 'astro';
import { HEADER, sections, url } from '../lib/llms';

export const GET: APIRoute = async () => {
  let out = HEADER;
  for (const s of await sections())
    for (const e of s.pages) out += `\n---\n\n# ${e.data.title}\n\nSource: ${url(e)}\n\n${(e.body ?? '').trim()}\n`;
  return new Response(out, { headers: { 'Content-Type': 'text/plain; charset=utf-8' } });
};
