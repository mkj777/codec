export type Contestant = { version: string; label: string; seconds: number; games: number; headStart: { games: number; seconds: number } };

export const shelfSize = 40;

export const contestants: [Contestant, Contestant] = [
  { version: '0.10.0', label: 'next version', seconds: 1.2, games: 40, headStart: { games: 20, seconds: 0.1 } },
  { version: '0.8.0', label: 'July 2026', seconds: 17, games: 37, headStart: { games: 0, seconds: 0 } },
];

export const foundAt = ({ seconds, games, headStart }: Contestant, time: number) => {
  if (time >= seconds) return games;
  if (time < headStart.seconds) return Math.floor((time / headStart.seconds) * headStart.games);
  const share = (time - headStart.seconds) / (seconds - headStart.seconds);
  return headStart.games + Math.floor(share * (games - headStart.games));
};

export const shownSeconds = (contestant: Contestant, time: number) => Math.min(time, contestant.seconds);

export const isOver = (time: number) => contestants.every((c) => time >= c.seconds);
