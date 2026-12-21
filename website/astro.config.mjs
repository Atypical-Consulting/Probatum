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
        { tag: 'meta', attrs: { property: 'og:image:width', content: '1280' } },
        { tag: 'meta', attrs: { property: 'og:image:height', content: '640' } },
        { tag: 'meta', attrs: { property: 'og:image:alt', content: 'Probatum: C# that the compiler proves' } },
        { tag: 'meta', attrs: { name: 'twitter:card', content: 'summary_large_image' } },
        { tag: 'meta', attrs: { name: 'theme-color', content: '#0f1a3d' } },
      ],
      sidebar: [
        { label: 'Start here', items: [{ autogenerate: { directory: 'start' } }] },
        { label: 'Tutorial', items: [{ autogenerate: { directory: 'tutorial' } }] },
        { label: 'The language', items: [{ autogenerate: { directory: 'language' } }] },
        { label: 'Guides', items: [{ autogenerate: { directory: 'guides' } }] },
        { label: 'Reference', items: [{ autogenerate: { directory: 'reference' } }] },
      ],
    }),
  ],
});
