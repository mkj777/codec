export const WORD = [...'Sundown'];
const SUN = WORD.indexOf('o');

export type Sunset = { drop: number[]; night: number };

const clamp = (value: number) => Math.min(1, Math.max(0, value));
const ease = (t: number) => t * t * (3 - 2 * t);

export const sunsetAt = (progress: number): Sunset => {
  const p = clamp(progress);
  return {
    drop: WORD.map((_, i) => {
      const start = i === SUN ? 0 : 0.24 + Math.abs(i - SUN) * 0.06;
      return ease(clamp((p - start) / 0.5));
    }),
    night: ease(clamp((p - 0.15) / 0.7)),
  };
};
