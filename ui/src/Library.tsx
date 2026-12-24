import { Plus } from "lucide-preact";
import { memo, useMemo, useRef, useState } from "react";
import type { PictureTones } from "./native";
import { tell } from "./native";
import { Button, useWindowed } from "./parts";
import { type Game, scan, set, useApp, useReady, useShelf } from "./store";
import { date, size } from "./text";

const INSET = 32;
const GAP = 26;
const TARGET = 204;
const TOP = 44;
const FOOT = 46;

export function Library() {
  const games = useShelf();
  const all = useReady();
  const view = useApp((s) => s.view);
  const query = useApp((s) => s.query);
  const sort = useApp((s) => s.settings.SelectedSortIndex ?? 0);
  const behind = useApp((s) => s.game !== null);
  const ready = useApp((s) => s.ready);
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
  const total = useMemo(() => games.reduce((sum, g) => sum + g.size, 0), [games]);
  const tag = view === "recent" ? null : sort === 2 || sort === 3 ? "size" : sort >= 4 ? "added" : null;
  return (
    <div class={`reveal absolute inset-0 ${behind ? "" : "shown"}`}>
      <div ref={shelf.ref} onScroll={shelf.onScroll} class="h-full overflow-y-scroll">
        <div style={{ height: TOP + rows * row + FOOT, paddingTop: TOP + shelf.first * row }} class="relative px-8">
          {width > 0 && (
            <div class={`grid ${dip}`} style={{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`, gap: GAP }}>
              {games.slice(shelf.first * columns, shelf.last * columns).map((game) => (
                <Cover key={game.id} game={game} tag={tag && (tag === "size" ? size(game.size) : date(game.added))} />
              ))}
            </div>
          )}
          {games.length > 0 && (
            <p class="absolute bottom-3 left-8 text-[12px] text-muted opacity-80">
              {games.length} {games.length === 1 ? "game" : "games"}, {size(total)}
            </p>
          )}
        </div>
      </div>
      {ready && !games.length && (all.length ? !query && <EmptyView view={view} /> : <EmptyShelf />)}
    </div>
  );
}

const EmptyView = (props: { view: string }) => (
  <div class="absolute inset-0 flex items-center justify-center text-[15px] text-muted">
    {props.view === "recent" ? "No recents." : "None installed! Wow, do you even need me?"}
  </div>
);

function EmptyShelf() {
  const busy = useApp((s) => s.importing.active);
  return (
    <div class="absolute inset-0 flex flex-col items-center justify-center gap-4">
      <img src="shrimpSleep.png" class="h-[150px] w-[228px] object-contain" />
      <h2 class="text-[24px] leading-8 font-bold">Nothing here yet.</h2>
      <div class="flex gap-2">
        <Button kind="primary" disabled={busy} onClick={() => tell("pick", { what: "game" })}>
          <Plus size={14} strokeWidth={2} />
          Add games
        </Button>
        <Button disabled={busy} onClick={scan}>Scan this PC</Button>
      </div>
    </div>
  );
}

const Cover = memo(({ game, tag }: { game: Game; tag: string | null }) => {
  const [art, setArt] = useState<string>();
  return (
    <button
      aria-label={game.name}
      class={`cover ${game.installed ? "" : "away"}`}
      style={art ? { "--art": art } : undefined}
      onClick={() => set({ game: game.id, overlay: null })}
      onKeyDown={(e) => {
        if (!(e.shiftKey && e.key === "F10") && e.key !== "ContextMenu") return;
        const box = e.currentTarget.getBoundingClientRect();
        set({ menu: { game: game.id, x: box.left + 24, y: box.top + 24 } });
      }}
      onContextMenu={(e) => {
        e.preventDefault();
        set({ menu: { game: game.id, x: e.clientX, y: e.clientY } });
      }}
    >
      <img src={game.cover!} onLoad={(e) => setArt((e as PictureTones).accent)} />
      {tag && <span class="absolute right-2 bottom-2 rounded-small bg-[#101010b8] px-2 py-[2px] text-[12px] leading-4 text-white">{tag}</span>}
    </button>
  );
});
