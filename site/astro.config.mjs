// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLinksValidator from 'starlight-links-validator';
import { satteri } from '@astrojs/markdown-satteri';
import footnoteLabels from './src/lib/footnote-labels.mjs';
import { sidebarItems, starlightLocales } from './src/lib/site-nav.mjs';

export default defineConfig({
  site: 'https://mckcieply.github.io',
  base: '/Auth-Core',
  markdown: { processor: satteri({ hastPlugins: [footnoteLabels] }) },
  integrations: [
    starlight({
      title: 'Auth-Core',
      favicon: '/favicon.svg',
      defaultLocale: 'root',
      locales: starlightLocales(),
      social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/MckCieply/Auth-Core' }],
      editLink: { baseUrl: 'https://github.com/MckCieply/Auth-Core/edit/main/site/' },
      pagination: false,
      lastUpdated: false,
      components: {
        Footer: './src/components/Footer.astro',
        Hero: './src/components/Hero.astro',
        PageTitle: './src/components/PageTitle.astro',
      },
      customCss: [
        '@fontsource/space-grotesk/400.css',
        '@fontsource/space-grotesk/500.css',
        '@fontsource/space-grotesk/700.css',
        '@fontsource/ibm-plex-mono/400.css',
        '@fontsource/ibm-plex-mono/500.css',
        '@fontsource/manrope/cyrillic-400.css',
        '@fontsource/manrope/cyrillic-500.css',
        '@fontsource/manrope/cyrillic-700.css',
        './src/styles/theme.css',
      ],
      sidebar: sidebarItems(),
      // The dev-stack guide names the stack's localhost addresses; they are not links to check (spec 0022).
      plugins: [starlightLinksValidator({ errorOnLocalLinks: false })],
    }),
  ],
});
