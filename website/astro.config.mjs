// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import sitemap from '@astrojs/sitemap';

const OG_IMAGE = 'https://atypical-consulting.github.io/Probatum/og.png';

// The landing page is src/pages/index.astro; Starlight serves the documentation around it.
export default defineConfig({
  site: 'https://atypical-consulting.github.io',
  base: '/Probatum/',
  trailingSlash: 'always',
  integrations: [
    sitemap(),
    starlight({
      title: 'Probatum',
      description: 'C# with contracts that the compiler proves: a fork of Roslyn with a formal verifier, in the spirit of Dafny.',
      logo: { src: './src/assets/mark.svg', alt: 'Probatum' },
      favicon: '/favicon.svg',
      social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/Atypical-Consulting/Probatum' }],
      editLink: { baseUrl: 'https://github.com/Atypical-Consulting/Probatum/edit/features/contracts/website/' },
      customCss: ['@fontsource-variable/archivo', '@fontsource-variable/jetbrains-mono', './src/styles/docs.css'],
      head: [
        { tag: 'meta', attrs: { property: 'og:image', content: OG_IMAGE } },
        { tag: 'meta', attrs: { name: 'twitter:image', content: OG_IMAGE } },
      ],
      sidebar: [
        { label: 'Start here', items: [{ autogenerate: { directory: 'start' } }] },
        { label: 'The language', items: [{ autogenerate: { directory: 'language' } }] },
        { label: 'Guides', items: [{ autogenerate: { directory: 'guides' } }] },
        { label: 'Reference', items: [{ autogenerate: { directory: 'reference' } }] },
      ],
    }),
  ],
});
