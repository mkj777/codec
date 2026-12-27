import { globSync, readFileSync } from 'node:fs';
import { expect, test } from 'vitest';

const sources = globSync('src/**/*.{ts,tsx}').map((file) => ({ file: file.replaceAll('\\', '/'), text: readFileSync(file, 'utf8') }));
const imports = (text: string) => [...text.matchAll(/(?:from|import)\s*\(?\s*'([^']+)'/g)].map((m) => m[1]);

test('US-139 the domain knows neither React nor the browser libraries nor outer layers', () => {
  const domain = sources.filter(({ file }) => file.includes('/domain/'));
  expect(domain.length).toBeGreaterThan(4);
  for (const { file, text } of domain)
    for (const target of imports(text)) {
      expect(target.startsWith('.'), `${file} imports ${target}`).toBe(true);
      expect(/\/(ui|infrastructure)\//.test(target), `${file} imports ${target}`).toBe(false);
    }
});

test('US-139 only infrastructure talks to three.js', () => {
  for (const { file, text } of sources)
    if (imports(text).some((i) => i === 'three' || i.startsWith('three/'))) expect(file).toContain('/infrastructure/');
});
