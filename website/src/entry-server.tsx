import { StrictMode } from 'react';
import { renderToString } from 'react-dom/server';
import { App } from './App';
import { NotFound } from './NotFound';
import { page, structuredData } from './seo/domain/page';

const escape = (text: string) => text.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;');
const meta = (key: 'name' | 'property', name: string, content: string) => `<meta ${key}="${name}" content="${escape(content)}" />`;

export const home = {
  app: renderToString(<StrictMode><App /></StrictMode>),
  head: [
    `<title>${escape(page.title)}</title>`,
    meta('name', 'description', page.description),
    meta('name', 'robots', 'index, follow, max-image-preview:large'),
    `<link rel="canonical" href="${page.url}" />`,
    meta('property', 'og:type', 'website'),
    meta('property', 'og:site_name', 'Sundown'),
    meta('property', 'og:locale', 'en_US'),
    meta('property', 'og:url', page.url),
    meta('property', 'og:title', page.title),
    meta('property', 'og:description', page.description),
    meta('property', 'og:image', page.image),
    meta('property', 'og:image:width', '1200'),
    meta('property', 'og:image:height', '630'),
    meta('property', 'og:image:alt', page.imageText),
    meta('name', 'twitter:card', 'summary_large_image'),
    `<script type="application/ld+json">${JSON.stringify(structuredData()).replaceAll('<', '\\u003c')}</script>`,
  ].join('\n    '),
};

export const notFound = {
  app: renderToString(<NotFound />),
  head: `<title>Page not found | Sundown</title>\n    ${meta('name', 'robots', 'noindex')}`,
};
