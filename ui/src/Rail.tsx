import { PanelLeftClose, Search, Settings, SlidersHorizontal, Star } from "lucide-preact";
import { memo, useEffect } from "react";
import { IconButton, useWindowed } from "./parts";
import { configure, isModal, set, type Game, useApp, useRail, useReady } from "./store";

const ROW = 29;

export function Rail() {
  const covered = useApp(isModal);
  const open = useApp((s) => !s.settings.IsSidebarCollapsed);
  const query = useApp((s) => s.query);
  const any = useReady().length > 0;
  const first = useRail()[0]?.id;
  return (
    <aside
      class={`relative h-full flex-none overflow-hidden bg-rail transition-[width] duration-[180ms] ease-out ${open ? "w-60" : "w-0"}`}
      inert={covered || !open}
      onContextMenu={() => !useApp.getState().menu && configure({ IsSidebarCollapsed: true })}
    >
      <div
        class={`flex h-full w-60 flex-col border-r border-line transition-opacity duration-[160ms] ease-out ${open ? "" : "opacity-0"}`}
      >
        <header class="flex h-10 flex-none items-center justify-between pr-[11px] pl-4" data-window="drag">
          <button class="text-[18px] leading-6 font-bold tracking-[-0.27px]" data-window="page" onClick={() => set({ game: null, overlay: null })}>
            Codec
          </button>
          <span data-window="page">
            <IconButton icon={PanelLeftClose} label="Hide the sidebar" class="h-[26px] w-7 text-ink-quiet" onClick={() => configure({ IsSidebarCollapsed: true })} />
          </span>
        </header>
        <div class="flex flex-none gap-[5px] px-[10px] pt-[7px] pb-3">
          <label class="flex h-7 flex-1 items-center gap-2 rounded-medium bg-wash px-[10px] text-muted transition-colors duration-150 focus-within:bg-wash-press hover:bg-wash-press">
            <Search size={13} strokeWidth={1.75} class="flex-none" />
            <span class="relative h-5 flex-1">
              {!query && <span class="pointer-events-none absolute inset-0 leading-5 text-muted">Search</span>}
              <input
                id="search"
                class="absolute inset-0 h-5 w-full bg-transparent text-[13.5px] leading-5 text-ink outline-none"
                aria-label="Search"
                value={query}
                onInput={(e) => set({ query: e.currentTarget.value })}
                onKeyDown={(e) => {
                  if (e.key === "Enter" && first) set({ game: first, overlay: null });
                }}
              />
            </span>
          </label>
          <IconButton
            icon={SlidersHorizontal}
            label="Filter and sort"
            size={14}
            class="h-7 w-7 rounded-medium bg-wash hover:bg-wash-press"
            onClick={() => set((s) => ({ panel: s.panel === "filter" ? null : "filter" }))}
          />
        </div>
        <GameList />
        {any && (
          <div class="flex h-[140px] flex-none items-end justify-center pb-2">
            <img src="shrimpSleep.png" class="h-[134px] w-[204px] object-contain" />
          </div>
        )}
        <button
          class="flex h-[39px] flex-none items-center gap-2 border-t border-line px-4 text-muted transition-colors duration-150 hover:bg-row-hover hover:text-ink"
          onClick={() => set({ panel: "options" })}
        >
          <Settings size={14} strokeWidth={1.75} />
          Options
        </button>
      </div>
    </aside>
  );
}

function GameList() {
  const games = useRail();
  const any = useReady().length > 0;
  const current = useApp((s) => s.game);
  const query = useApp((s) => s.query);
  const first = games[0]?.id;
  useEffect(() => {
    if (query.trim() && first && useApp.getState().game) set({ game: first, overlay: null });
  }, [query, first]);
  const list = useWindowed(games.length, ROW, 6);
  return (
    <div class="relative min-h-0 flex-1">
      <div ref={list.ref} onScroll={list.onScroll} class="h-full overflow-y-scroll px-[10px]">
        <div style={{ height: games.length * ROW + 24, paddingTop: list.first * ROW }}>
          {games.slice(list.first, list.last).map((game) => (
            <Row key={game.id} game={game} on={game.id === current} />
          ))}
        </div>
      </div>
      {!games.length && <p class="absolute top-1 left-[17px] text-muted">{any ? "Nothing found" : "No games yet"}</p>}
      <div class="pointer-events-none absolute inset-x-0 bottom-0 h-10 bg-linear-to-t from-rail to-transparent" />
    </div>
  );
}

const Row = memo(({ game, on }: { game: Game; on: boolean }) => (
  <button
    onClick={() => set({ game: game.id, overlay: null })}
    onContextMenu={(e) => {
      e.preventDefault();
      e.stopPropagation();
      set({ menu: { game: game.id, x: e.clientX, y: e.clientY } });
    }}
    class={`relative mb-px flex h-7 w-full items-center gap-2 rounded-small pr-2 pl-[7px] transition-colors duration-[140ms] ${
      on ? "on bg-row-selected font-semibold text-ink" : "text-ink-quiet hover:bg-row-hover hover:text-ink"
    }`}
  >
    <span class="row-marker absolute top-[7px] left-0 h-[14px] w-[3px] rounded-full bg-primary" />
    {game.icon ? <img src={game.icon} class="size-[18px] flex-none rounded-[4px] object-cover" /> : <span class="size-[18px] flex-none rounded-[4px] bg-wash" />}
    <span class="min-w-0 flex-1 truncate">{game.name}</span>
    {game.favourite && <Star size={12} strokeWidth={1.75} class="flex-none text-star" />}
  </button>
));
