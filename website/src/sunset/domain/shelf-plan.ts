export type Case = { x: number; y: number; z: number; width: number; height: number; depth: number; lean: number; tone: number; light: number };
export type Board = { x: number; y: number; z: number; width: number; height: number; depth: number };
export type ShelfPlan = { cases: Case[]; boards: Board[] };

const ROWS = [3, 0.2, -2.6, -5.4];
const UNIT = 3.6;
const REACH = 21;
const FORMATS = [1.9, 1.72, 2.02];

const randomFrom = (seed: number) => () => {
  seed = (seed + 0x6d2b79f5) | 0;
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};

const floorAt = (x: number) => Math.max(0, Math.abs(x) - 3) * 0.06;

export const planShelf = (reach = REACH): ShelfPlan => {
  const random = randomFrom(1910);
  const cases: Case[] = [];
  const boards: Board[] = [];
  ROWS.forEach((z, row) => {
    for (let left = -REACH + (row % 2) * (UNIT / 2); left < REACH; left += UNIT) {
      const floor = floorAt(left + UNIT / 2);
      boards.push({ x: left + UNIT / 2, y: floor / 2 - 0.06, z, width: UNIT - 0.04, height: floor + 0.12, depth: 1.5 });
      const end = left + UNIT - 0.1 - random() * 0.9;
      let x = left + 0.08;
      while (x < end) {
        const height = FORMATS[Math.floor(random() ** 2 * FORMATS.length)];
        const width = random() > 0.86 ? 0.44 : 0.25;
        const last = x + width + 0.62 > end;
        const lean = last && random() > 0.4 ? 0.2 : 0;
        const room = lean ? width + Math.sin(lean) * height : width;
        if (x + room > left + UNIT - 0.04) break;
        cases.push({ x: x + room / 2, y: floor + height / 2, z: z + (random() - 0.5) * 0.12, width, height, depth: 1.1, lean, tone: random(), light: random() });
        x += room + 0.015;
      }
    }
  });
  return { cases: cases.filter((c) => Math.abs(c.x) <= reach), boards: boards.filter((b) => Math.abs(b.x) - b.width / 2 <= reach) };
};
