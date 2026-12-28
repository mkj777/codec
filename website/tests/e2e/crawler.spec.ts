import { createHash } from 'node:crypto';
import { expect, test } from '@playwright/test';

test.skip(({ isMobile }) => isMobile);

test('US-136 the whole text is in the HTML, without JavaScript', async ({ request }) => {
  const html = await (await request.get('/')).text();
  for (const text of ['One library to rule them all', 'Forty games in 1.2 seconds', 'Is Sundown an alternative to Playnite?', 'Playnite is the better choice if', 'Riot Games', 'application/ld+json', 'rel="canonical" href="https://sundown.maximiliankielholz.de/"'])
    expect(html).toContain(text);
  expect(html.match(/<h1/g)).toHaveLength(1);
});

test('US-136 robots, sitemap and llms.txt name the right address', async ({ request }) => {
  expect(await (await request.get('/robots.txt')).text()).toContain('Sitemap: https://sundown.maximiliankielholz.de/sitemap.xml');
  expect(await (await request.get('/sitemap.xml')).text()).toContain('<loc>https://sundown.maximiliankielholz.de/</loc>');
  expect(await (await request.get('/llms.txt')).text()).toContain('# Sundown');
});

test('US-136 the preview picture is 1200 by 630, and its address changes with it', async ({ request }) => {
  const png = await (await request.get('/og.png')).body();
  expect([png.readUInt32BE(16), png.readUInt32BE(20)]).toEqual([1200, 630]);
  const version = createHash('sha256').update(png).digest('hex').slice(0, 8);
  expect(await (await request.get('/')).text()).toContain(`<meta property="og:image" content="https://sundown.maximiliankielholz.de/og.png?v=${version}" />`);
});

test('US-136 the page for unknown addresses is not indexed', async ({ request }) => {
  const html = await (await request.get('/404.html')).text();
  expect(html).toContain('noindex');
  expect(html).toContain('Go to Sundown');
});
