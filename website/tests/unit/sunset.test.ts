import sharp from 'sharp';
import { expect, test } from 'vitest';
import { sunsetAt, WORD } from '../../src/sunset/domain/sunset';

test('US-131 at the top of the page the sun stands in the word and it is dusk', () => {
  const start = sunsetAt(0);
  expect(start.drop.every((d) => d === 0)).toBe(true);
  expect(start.night).toBe(0);
});

test('US-131 the sun goes first, the other letters follow, then it is night', () => {
  const sun = WORD.indexOf('o');
  const middle = sunsetAt(0.4).drop;
  expect(Math.max(...middle)).toBe(middle[sun]);
  expect(middle.filter((d) => d === middle[sun])).toHaveLength(1);
  const end = sunsetAt(1);
  expect(end.drop.every((d) => d === 1)).toBe(true);
  expect(end.night).toBe(1);
});

test('US-131 progress outside of the page is held at its ends', () => {
  expect(sunsetAt(-1)).toEqual(sunsetAt(0));
  expect(sunsetAt(2)).toEqual(sunsetAt(1));
});

test('US-131 no sky is left on the mountains, where it would lie in front of the sun', async () => {
  const { data, info } = await sharp('public/hero/valley-front.webp').raw().toBuffer({ resolveWithObject: true });
  expect(info.channels).toBe(4);
  const bright: number[] = [];
  for (let x = Math.round(info.width * 0.25); x < info.width; x++) {
    let y = 0;
    while (data[(y * info.width + x) * 4 + 3] < 250) y++;
    if (data[((y + 6) * info.width + x) * 4] > 170) bright.push(x);
  }
  expect(bright).toEqual([]);
});
