import { chromium } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { preview } from 'vite';

const server = await preview({ preview: { port: 4419, strictPort: true }, logLevel: 'silent' });
const browser = await chromium.launch();
try {
  const og = await browser.newPage({ viewport: { width: 1200, height: 630 }, reducedMotion: 'reduce' });
  await og.goto('http://localhost:4419/');
  await og.addStyleTag({ content: 'header, main section a { display: none !important }' });
  await og.waitForSelector('canvas[data-shelf=resting]');
  await og.waitForTimeout(700);
  await og.screenshot({ path: 'public/og.png' });
  const icon = await browser.newPage({ viewport: { width: 180, height: 180 } });
  await icon.setContent(`<body style="margin:0;background:#26384a">${readFileSync('public/favicon.svg', 'utf8')}`);
  await icon.screenshot({ path: 'public/apple-touch-icon.png' });
} finally {
  await browser.close();
  await server.close();
}
