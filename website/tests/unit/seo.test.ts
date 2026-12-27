import { expect, test } from 'vitest';
import { features, questions } from '../../src/product/domain/product';
import { currentRelease } from '../../src/distribution/domain/release';
import { page, structuredData } from '../../src/seo/domain/page';

test('US-136 title and description fit into a search result', () => {
  expect(page.title.length).toBeLessThanOrEqual(60);
  expect(page.description.length).toBeLessThanOrEqual(155);
  expect(page.title).toContain('Sundown');
  expect(page.title.toLowerCase()).toContain('game launcher');
});

test('US-136 the structured data describes the release people can download', () => {
  const app = structuredData()['@graph'].find((node) => node['@type'] === 'SoftwareApplication')!;
  expect(app).toMatchObject({ name: 'Sundown', softwareVersion: currentRelease.version, url: page.url, offers: { price: '0' } });
  expect(app.alternateName).toContain('Codec');
  expect(app.featureList).toEqual(features.map((f) => f.name));
});

test('US-135 the questions people search for are answered', () => {
  const asked = questions.map((q) => q.question).join(' ');
  for (const word of ['free', 'account', 'Playnite', 'launchers', 'Windows 11', 'Codec', 'data']) expect(asked).toContain(word);
});
