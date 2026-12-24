import { memo, useMemo, useRef, useState } from "react";
import type { PictureTones } from "./native";
import { useWindowed } from "./parts";
import { type Game, set, useApp, useShown } from "./store";

const INSET = 32;
const GAP = 26;
const TARGET = 204;
const TOP = 44;
const FOOT = 46;

export function Library() {
  const games = useShown();
  const behind = useApp((s) => s.game !== null);
  const [width, setWidth] = useState(0);
  const inner = width - INSET * 2;
  const columns = Math.max(1, Math.floor((inner + GAP) / (TARGET + GAP)));
  const changes = useRef({ columns, count: 0 });
  if (width > 0 && changes.current.columns !== columns) {
    changes.current = { columns, count: changes.current.count + 1 };
  }
  const dip = changes.current.count > 1 ? `dip-${changes.current.count % 2}` : "";
  const cover = Math.max(1, (inner - GAP * (columns - 1)) / columns);
  const row = cover * 1.5 + GAP;
  const rows = Math.ceil(games.length / columns);
  const shelf = useWindowed(rows, row, 1);
  if (shelf.width !== width) setWidth(shelf.width);
  const size = useMemo(() => games.reduce((sum, g) => sum + g.sizeGb, 0), [games]);
  return (
    <div class={`reveal absolute inset-0 ${behind ? "" : "shown"}`}>
      <div ref={shelf.ref} onScroll={shelf.onScroll} class="h-full overflow-y-scroll">
        <div style={{ height: TOP + rows * row + FOOT, paddingTop: TOP + shelf.first * row }} class="relative px-8">
          {width > 0 && (
            <div class={`grid ${dip}`} style={{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`, gap: GAP }}>
              {games.slice(shelf.first * columns, shelf.last * columns).map((game) => (
                <Cover key={game.id} game={game} />
              ))}
            </div>
          )}
          <p class="absolute bottom-3 left-8 text-[12px] text-muted opacity-80">
            {games.length} games, {size >= 1000 ? `${(size / 1000).toFixed(1)} TB` : `${Math.round(size)} GB`}
          </p>
        </div>
      </div>
    </div>
  );
}

const Cover = memo(({ game }: { game: Game }) => {
  const [art, setArt] = useState<string>();
  return (
    <button
      aria-label={game.name}
      class={`cover ${game.installed ? "" : "away"}`}
      style={art ? { "--art": art } : undefined}
      onClick={() => set({ game: game.id })}
      onContextMenu={(e) => {
        e.preventDefault();
        set({ menu: { game: game.id, x: e.clientX, y: e.clientY } });
      }}
    >
      {game.cover && <img src={game.cover} onLoad={(e) => setArt((e as PictureTones).accent)} />}
    </button>
  );
});
