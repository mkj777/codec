import { expect, test } from 'vitest';
import { contestants, foundAt, isOver, shownSeconds } from '../../src/replay/domain/search-replay';

const [next, july] = contestants;

test('US-133 the replay uses the measured times', () => {
  expect(next.seconds).toBe(1.2);
  expect(july.seconds).toBe(17);
  expect([next.games, july.games]).toEqual([40, 37]);
});

test('US-133 half of the games are there after a tenth of a second, all after 1.2', () => {
  expect(foundAt(next, 0)).toBe(0);
  expect(foundAt(next, 0.1)).toBe(20);
  expect(foundAt(next, 1.19)).toBeLessThan(40);
  expect(foundAt(next, 1.2)).toBe(40);
  expect(foundAt(next, 99)).toBe(40);
});

test('US-133 games never leave the shelf again', () => {
  for (const c of contestants)
    for (let t = 0, last = 0; t < c.seconds + 1; t += 0.05) {
      const now = foundAt(c, t);
      expect(now).toBeGreaterThanOrEqual(last);
      last = now;
    }
});

test('US-133 each clock stops at its own time and the replay ends with the slowest', () => {
  expect(shownSeconds(next, 5)).toBe(1.2);
  expect(shownSeconds(july, 5)).toBe(5);
  expect(isOver(16.9)).toBe(false);
  expect(isOver(17)).toBe(true);
});
