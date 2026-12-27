import { Button } from '@base-ui/react/button';
import { useEffect, useRef, useState } from 'react';
import { button } from '../../shared/ui/button';
import { contestants, foundAt, isOver, shelfSize, shownSeconds } from '../domain/search-replay';

const covers = Array.from({ length: shelfSize }, (_, i) => ({ height: [92, 78, 92, 100, 92, 78, 92][(i * i * 3 + i) % 7], tone: ['bg-sun', 'bg-paper', 'bg-haze', 'bg-sun-warm'][(i * 7) % 4] }));

export const SearchReplay = () => {
  const [time, setTime] = useState<number>();
  const frame = useRef(0);
  useEffect(() => () => cancelAnimationFrame(frame.current), []);

  const run = () => {
    cancelAnimationFrame(frame.current);
    const start = performance.now();
    const tick = () => {
      const seconds = (performance.now() - start) / 1000;
      setTime(seconds);
      if (!isOver(seconds)) frame.current = requestAnimationFrame(tick);
    };
    tick();
  };

  return (
    <div data-testid="replay">
      <ul className="space-y-10">
        {contestants.map((contestant) => {
          const found = time === undefined ? 0 : foundAt(contestant, time);
          return (
            <li key={contestant.version} data-found={found}>
              <p className="mb-3 flex items-baseline gap-3">
                <b className="text-name font-bold">{contestant.version}</b>
                <span className="text-haze">{contestant.label}</span>
                <span className="ml-auto text-title font-bold tabular-nums">{time === undefined ? contestant.seconds : shownSeconds(contestant, time).toFixed(1)} s</span>
              </p>
              <div aria-hidden="true" className="flex h-24 items-end gap-[3px] border-b-4 border-line md:h-36 md:gap-1.5">
                {covers.map((cover, i) => (
                  <i
                    key={i}
                    style={{ height: `${cover.height}%` }}
                    className={`flex-1 rounded-t-case transition-colors duration-150 ${i >= contestant.games ? 'invisible' : i < found ? cover.tone : 'bg-night-raised'}`}
                  />
                ))}
              </div>
            </li>
          );
        })}
      </ul>
      <Button className={`${button} mt-10`} onClick={run}>{time === undefined ? 'Run the search' : 'Run it again'}</Button>
    </div>
  );
};
