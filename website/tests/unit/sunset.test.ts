import { expect, test } from 'vitest';
import { sunsetAt, WORD } from '../../src/sunset/domain/sunset';
import { planShelf } from '../../src/sunset/domain/shelf-plan';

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

test('US-131 the shelf is the same on every visit and lowest where the sun sets', () => {
  expect(planShelf()).toEqual(planShelf());
  const { cases } = planShelf();
  const top = (from: number, to: number) => Math.max(...cases.filter((c) => Math.abs(c.x) >= from && Math.abs(c.x) < to).map((c) => c.y + c.height / 2));
  expect(top(0, 1.5)).toBeLessThan(top(8, 14));
});

test('US-138 a narrow screen gets only the cases it can show', () => {
  const phone = planShelf(6).cases;
  const all = planShelf().cases;
  expect(phone.length).toBeLessThan(all.length / 2);
  expect(phone.every((c) => Math.abs(c.x) <= 6)).toBe(true);
  expect(all).toEqual(expect.arrayContaining(phone));
});

test('US-131 cases on one board do not run into each other', () => {
  const boards = Map.groupBy(planShelf().cases.filter((c) => c.lean === 0), (c) => `${c.z.toFixed(2)}/${(c.y - c.height / 2).toFixed(2)}`);
  for (const row of boards.values()) {
    row.sort((a, b) => a.x - b.x);
    for (let i = 1; i < row.length; i++) expect(row[i].x - row[i].width / 2).toBeGreaterThanOrEqual(row[i - 1].x + row[i - 1].width / 2 - 1e-6);
  }
});
