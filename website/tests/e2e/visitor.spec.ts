import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

const sunTop = (page: Page) => page.getByTestId('sun').evaluate((el) => el.getBoundingClientRect().top);

test('US-130 the first screen says what Sundown is and offers the download', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
  await expect(page.getByRole('heading', { level: 1 })).toHaveAccessibleName(/Sundown.*One library to rule them all/);
  await expect(page.getByText(/free game library for Windows/).first()).toBeInViewport();
  await expect(page.getByRole('main').getByRole('link', { name: 'Download for Windows' }).first()).toBeInViewport({ ratio: 1 });
});

test('US-130 the main heading says one library to rule them all', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(/One library to rule them all$/);
  await expect(page.locator('body')).not.toContainText(/shelf/i);
});

test('US-130 the header waits until the large name has set', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/');
  const header = page.getByRole('banner');
  await expect(header).toBeHidden();
  await page.locator('#features').evaluate((section) => section.scrollIntoView({ behavior: 'instant' }));
  await expect(header).toBeVisible();
  await expect(header.getByRole('link', { name: 'Sundown' })).toBeInViewport();
  await page.evaluate(() => scrollTo({ top: 0, behavior: 'instant' }));
  await expect(header).toBeHidden();
});

test('US-130 at most one download button is in view, all the way down', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/');
  const visible = () =>
    page.locator('a[href*="releases/latest"], header a[href="#download"]').evaluateAll(
      (links) =>
        links.filter((link) => {
          const { top, bottom } = link.getBoundingClientRect();
          return bottom > 0 && top < innerHeight && link.checkVisibility({ opacityProperty: true, visibilityProperty: true });
        }).length,
    );
  await expect.poll(visible).toBe(1);
  const height = await page.evaluate(() => document.documentElement.scrollHeight - innerHeight);
  for (let share = 0; share <= 1; share += 0.05) {
    await page.evaluate((top) => scrollTo({ top, behavior: 'instant' }), height * share);
    await expect.poll(visible, { message: `at ${Math.round(share * 100)} %` }).toBeLessThanOrEqual(1);
  }
  await page.locator('#download').evaluate((section) => section.scrollIntoView({ behavior: 'instant' }));
  await expect.poll(visible).toBe(1);
});

test('US-132 a click on the button says that the download starts', async ({ page }) => {
  await page.route('**/releases/latest/**', (route) => route.fulfill({ status: 204 }));
  await page.goto('/');
  const button = page.getByRole('main').getByRole('link', { name: 'Download for Windows' }).first();
  const width = (await button.boundingBox())!.width;
  await button.click();
  await expect(page.getByRole('status').first()).toHaveText('Your download is starting');
  expect((await button.boundingBox())!.width).toBe(width);
});

test('US-130 the text stands in the free sky, a little above its middle', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/');
  const [above, below] = await page.evaluate(() => {
    const sky = document.querySelector('[data-testid=sky-text]')!.getBoundingClientRect().bottom;
    const parts = [...document.querySelectorAll('[data-testid=sky-text] :is([data-claim], p, a)')].map((e) => e.getBoundingClientRect()).filter((box) => box.top < sky);
    return [Math.min(...parts.map((box) => box.top)), sky - Math.max(...parts.map((box) => box.bottom))];
  });
  expect(above).toBeGreaterThan(30);
  expect(above / (above + below)).toBeGreaterThan(0.33);
  expect(above / (above + below)).toBeLessThan(0.5);
});

test('US-131 the sun is the o and sets behind the mountains as the page scrolls', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/');
  const before = await sunTop(page);
  const layer = (selector: string) => page.locator(selector).evaluate((el) => Number(getComputedStyle(el).zIndex));
  expect(await layer('[data-testid=valley]')).toBeGreaterThan(await layer('[data-testid=word]'));
  await page.evaluate(() => scrollTo({ top: innerHeight * 0.5, behavior: 'instant' }));
  await expect.poll(() => sunTop(page)).toBeGreaterThan(before + 100);
  await page.evaluate(() => scrollTo({ top: innerHeight, behavior: 'instant' }));
  await expect.poll(() => page.getByTestId('valley-night').evaluate((el) => getComputedStyle(el).opacity)).toBe('1');
});

test('US-131 without the pictures the page is complete', async ({ page }) => {
  await page.route('**/hero/**', (route) => route.abort());
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page.getByRole('main').getByRole('link', { name: 'Download for Windows' }).first()).toBeVisible();
});

test('US-138 nothing moves while nobody does anything', async ({ page }) => {
  await page.goto('/');
  await expect.poll(() => page.evaluate(() => document.getAnimations().filter((a) => a.playState === 'running').length), { timeout: 8000 }).toBe(0);
});

test('US-132 fireflies rise from the button only while the pointer is on it', async ({ page }, info) => {
  test.skip(info.project.name === 'phone');
  await page.goto('/');
  const button = page.getByRole('main').getByRole('link', { name: 'Download for Windows' }).first();
  const flying = () => page.getByTestId('fireflies').first().evaluate((el) => el.getAnimations({ subtree: true }).filter((a) => a instanceof CSSAnimation && a.playState === 'running').length);
  expect(await flying()).toBe(0);
  await button.hover();
  await expect.poll(flying).toBeGreaterThan(5);
  await page.mouse.move(5, 5);
  await expect.poll(flying).toBe(0);
});

test('US-131 at the end the valley stands free above the footer and fades into it', async ({ page }) => {
  await page.goto('/');
  const gap = () => page.evaluate(() => document.querySelector('footer')!.getBoundingClientRect().top - document.querySelector('[data-testid=valley]')!.getBoundingClientRect().bottom);
  await page.evaluate(() => scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' }));
  await expect.poll(async () => Math.abs(await gap())).toBeLessThanOrEqual(2);
  const text = await page.locator('#download p').last().evaluate((el) => el.getBoundingClientRect().bottom / innerHeight);
  expect(text).toBeLessThan(0.6);
  await page.evaluate(() => scrollTo({ top: 0, behavior: 'instant' }));
  await expect.poll(() => page.getByTestId('valley').evaluate((el) => el.getBoundingClientRect().top)).toBe(0);
});

test('US-132 every download link leads to the installer, and the page says what it is', async ({ page }) => {
  await page.goto('/');
  const links = page.getByRole('link', { name: 'Download for Windows' });
  expect(await links.count()).toBeGreaterThanOrEqual(2);
  for (const link of await links.all()) await expect(link).toHaveAttribute('href', 'https://github.com/mkj777/sundown/releases/latest/download/Sundown-win-Setup.exe');
  const section = page.locator('#download');
  await expect(section).toContainText('0.10.0');
  await expect(section).toContainText('19 MB');
  await expect(page.locator('body')).not.toContainText(/codec/i);
});

test('US-133 the search runs at its real speed and can be run again', async ({ page }) => {
  await page.goto('/');
  const race = page.getByTestId('replay');
  const lanes = race.getByRole('listitem');
  await race.getByRole('button', { name: 'Run the search' }).click();
  await expect(lanes.nth(0)).toHaveAttribute('data-found', '40', { timeout: 4000 });
  expect(Number(await lanes.nth(1).getAttribute('data-found'))).toBeLessThan(20);
  await race.getByRole('button', { name: 'Run it again' }).click();
  await expect(lanes.nth(0)).toHaveAttribute('data-found', '40', { timeout: 4000 });
});

test('US-134 six features, each with a drawn icon that moves on its own once', async ({ page }) => {
  await page.goto('/');
  const items = page.locator('#features').getByRole('listitem');
  await expect(items).toHaveCount(6);
  await expect(items.locator('svg[data-icon]')).toHaveCount(6);
  await items.first().scrollIntoViewIfNeeded();
  await expect(items.first().locator('svg')).toHaveAttribute('data-played', 'true');
});

test('US-135 a question opens with the keyboard and closes again', async ({ page }) => {
  await page.goto('/');
  const question = page.getByRole('button', { name: 'Is Sundown free?' });
  await question.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByText(/open source under the MIT license/)).toBeVisible();
  await page.keyboard.press('Enter');
  await expect(page.getByText(/open source under the MIT license/)).toBeHidden();
});

test('US-137 no accessibility violations, no sideways scrolling, no errors', async ({ page }) => {
  const errors: string[] = [];
  page.on('console', (m) => m.type() === 'error' && errors.push(m.text()));
  page.on('pageerror', (e) => errors.push(e.message));
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/');
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  const { violations } = await new AxeBuilder({ page }).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target).join(', ')}`)).toEqual([]);
  expect(errors).toEqual([]);
});

test('US-137 on a phone the menu opens, leads to a section and closes', async ({ page }, info) => {
  test.skip(info.project.name !== 'phone');
  await page.goto('/');
  await page.locator('#speed').evaluate((section) => section.scrollIntoView({ behavior: 'instant' }));
  await page.getByRole('button', { name: 'Menu' }).click();
  await page.getByRole('dialog').getByRole('link', { name: 'Questions' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
  await expect(page.getByRole('heading', { name: 'Questions' })).toBeInViewport();
});
