import { chromium } from '@playwright/test';
import { launch } from 'chrome-launcher';
import lighthouse from 'lighthouse';
import { preview } from 'vite';

const goals = { performance: 90, accessibility: 100, 'best-practices': 100, seo: 100 };
const server = await preview({ preview: { port: 4418, strictPort: true }, logLevel: 'silent' });
const chrome = await launch({ chromePath: chromium.executablePath(), chromeFlags: ['--headless=new'] });
let failed = false;
try {
  const { lhr } = await lighthouse('http://localhost:4418/', { port: chrome.port, onlyCategories: Object.keys(goals) });
  for (const [name, goal] of Object.entries(goals)) {
    const score = Math.round(lhr.categories[name].score * 100);
    failed ||= score < goal;
    console.log(`US-137 ${name}: ${score} (goal ${goal})`);
  }
  for (const id of ['largest-contentful-paint', 'total-blocking-time', 'cumulative-layout-shift']) console.log(`  ${id}: ${lhr.audits[id].displayValue}`);
  const missed = Object.values(lhr.audits).filter((a) => a.score !== null && a.score < 0.9 && a.scoreDisplayMode !== 'informative');
  for (const audit of missed) console.log(`  ${audit.id}: ${audit.displayValue ?? audit.title}`);
} finally {
  chrome.kill();
  await server.close();
}
process.exit(failed ? 1 : 0);
