import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const { home, notFound } = await import(pathToFileURL('dist-ssr/entry-server.js').href);
const template = readFileSync('dist/index.html', 'utf8');
const font = readdirSync('dist/assets').find((f) => /^gabarito-latin-wght.*\.woff2$/.test(f));
if (!font) throw new Error('The latin font file is missing in dist/assets.');
const preload = `<link rel="preload" href="/assets/${font}" as="font" type="font/woff2" crossorigin />`;
const styled = template.replace(/<link rel="stylesheet"[^>]*href="\/(assets\/[^"]+\.css)"[^>]*>/, (_, file) => `<style>${readFileSync(`dist/${file}`, 'utf8')}</style>`);
const pictureVersion = createHash('sha256').update(readFileSync('dist/og.png')).digest('hex').slice(0, 8);
const versioned = { ...home, head: home.head.replaceAll('/og.png', `/og.png?v=${pictureVersion}`) };
const fill = (html, { app, head }) => html.replace('<!--head-->', () => `${head}\n    ${preload}`).replace('<!--app-->', () => app);

writeFileSync('dist/index.html', fill(styled, versioned));
writeFileSync('dist/404.html', fill(styled, notFound).replace(/<script type="module"[^>]*><\/script>/, ''));
rmSync('dist-ssr', { recursive: true });
