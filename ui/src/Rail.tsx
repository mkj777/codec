import { PanelLeftClose, Search, Star, X } from "lucide-preact";
import { memo, useEffect, useMemo } from "react";
import { Chip } from "./Franchise";
import { menuOn } from "./input";
import { IconButton, MenuItem, Reveal, useWindowed } from "./parts";
import { choice, choices, from, history } from "./shelf";
import { configure, isModal, set, type Game, useAnswer, useApp, useReady } from "./store";

const ROW = 32;

/** The search, and below it what was played, back through time. */
export function Rail() {
  const covered = useApp(isModal);
  const open = useApp((s) => !s.settings.IsSidebarCollapsed);
  return (
    <aside
      class={`relative h-full flex-none overflow-hidden bg-rail transition-[width] duration-[180ms] ease-out ${open ? "w-60" : "w-0"}`}
      inert={covered || !open}
      onContextMenu={() => !useApp.getState().menu && configure({ IsSidebarCollapsed: true })}
    >
      <div class={`relative flex h-full w-60 flex-col transition-opacity duration-[160ms] ease-out ${open ? "" : "opacity-0"}`}>
        <header class="flex flex-none items-center gap-1 pt-[10px] pr-2 pb-1 pl-[10px]" data-window="drag">
          <SearchField />
          <span data-window="page">
            <IconButton
              icon={PanelLeftClose}
              label="Hide the sidebar"
              class="size-8 rounded-medium text-ink-quiet"
              onClick={() => configure({ IsSidebarCollapsed: true })}
            />
          </span>
        </header>
        <History />
        <Choices />
      </div>
    </aside>
  );
}

function SearchField() {
  const query = useApp((s) => s.query);
  const chosen = choice(useApp((s) => s.choice));
  const first = useAnswer()?.games[0]?.id;
  const open = useApp((s) => s.panel === "search");
  return (
    <div
      data-search
      data-window="page"
      class="flex h-8 min-w-0 flex-1 items-center gap-2 rounded-medium bg-wash px-[10px] text-ink-quiet transition-colors duration-150 focus-within:bg-wash-press hover:bg-wash-press"
      onClick={() => {
        document.getElementById("search")?.focus();
        if (!query) set({ panel: "search" });
      }}
    >
      <Search size={14} strokeWidth={1.75} class="flex-none" />
      {chosen && (
        <button
          aria-label={`Clear ${chosen.name}`}
          class="flex h-6 min-w-0 flex-none items-center gap-1 rounded-small bg-primary pr-[6px] pl-2 text-[12.5px] font-semibold text-on-primary"
          onClick={(e) => {
            e.stopPropagation();
            set({ choice: null, panel: null });
          }}
        >
          <span class="max-w-[104px] truncate">{chosen.name}</span>
          <X size={12} strokeWidth={2.5} />
        </button>
      )}
      <span class="relative h-5 min-w-0 flex-1">
        {!query && !chosen && <span class="pointer-events-none absolute inset-0 leading-5">Search</span>}
        <input
          id="search"
          class="absolute inset-0 h-5 w-full bg-transparent text-[13.5px] leading-5 text-ink outline-none"
          aria-label="Search"
          value={query}
          onInput={(e) => set({ query: e.currentTarget.value, choice: null, panel: null, game: null, overlay: null })}
          onKeyDown={(e) => {
            if (e.key === "Enter" && query && first) {
              e.currentTarget.blur();
              set({ game: first, overlay: null });
            } else if (e.key === "ArrowDown" && query) {
              e.stopPropagation();
              document.querySelector<HTMLElement>(".face")?.focus();
            } else if (e.key === "ArrowDown" && !open) {
              e.stopPropagation();
              set({ panel: "search" });
            } else if (e.key === "Backspace" && !query) set({ choice: null });
          }}
        />
      </span>
    </div>
  );
}

/** What is needed now and then waits here, below the search, and nowhere else. */
function Choices() {
  const open = useApp((s) => s.panel === "search");
  const chosen = useApp((s) => s.choice);
  const ready = useReady();
  const sources = useMemo(() => [...new Set(ready.map((g) => g.source))].filter(Boolean).sort(), [ready]);
  const offered = useMemo(() => choices.filter((c) => ready.some(c.has)), [ready]);
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => !(e.target as Element).closest("[data-search]") && set({ panel: null });
    document.addEventListener("mousedown", onDown);
    return () => document.removeEventListener("mousedown", onDown);
  }, [open]);
  const pick = (id: string) => {
    (document.activeElement as HTMLElement | null)?.blur();
    set({ choice: id === chosen ? null : id, query: "", panel: null, game: null, overlay: null });
  };
  return (
    <Reveal open={open} class="absolute top-[48px] left-[10px] w-[220px]">
      <div data-search data-layer={open ? "" : undefined} class="popup menu rounded-medium p-[6px]">
        {offered.map(({ id, name }) => (
          <MenuItem key={id} on={id === chosen} onClick={() => pick(id)}>
            {name}
          </MenuItem>
        ))}
        {sources.length > 1 && (
          <div class="mt-[6px] flex flex-wrap gap-[6px] border-t border-line px-1 pt-3 pb-[6px]">
            {sources.map((name) => (
              <Chip key={name} on={from(name).id === chosen} onClick={() => pick(from(name).id)}>
                {name}
              </Chip>
            ))}
          </div>
        )}
      </div>
    </Reveal>
  );
}

function History() {
  const ready = useReady();
  const lines = useMemo(() => history(ready), [ready]);
  const current = useApp((s) => s.game);
  const list = useWindowed(lines.length, ROW, 6);
  return (
    <div class="relative min-h-0 flex-1">
      <div ref={list.ref} onScroll={list.onScroll} class="h-full overflow-y-scroll px-[10px]">
        <div style={{ height: lines.length * ROW + 24, paddingTop: list.first * ROW }}>
          {lines.slice(list.first, list.last).map((line) =>
            typeof line === "string" ? (
              <h2 key={line} class="flex h-8 items-end px-[7px] pb-[5px] text-[13px] leading-[18px] font-bold text-primary">
                {line}
              </h2>
            ) : (
              <Row key={line.id} game={line} on={line.id === current} />
            ),
          )}
        </div>
      </div>
      {!lines.length && <p class="absolute top-2 left-[17px] text-muted">What you play shows up here.</p>}
      <div class="pointer-events-none absolute inset-x-0 bottom-0 h-10 bg-linear-to-t from-rail to-transparent" />
    </div>
  );
}

const Row = memo(({ game, on }: { game: Game; on: boolean }) => (
  <button
    onClick={() => set({ game: game.id, overlay: null })}
    {...menuOn(game.id)}
    class={`relative mb-px flex h-[31px] w-full items-center gap-[10px] rounded-small pr-2 pl-[7px] transition-colors duration-[140ms] ${
      on ? "on bg-row-selected font-semibold text-ink" : `${game.installed ? "text-ink-soft" : "text-muted"} hover:bg-row-hover hover:text-ink`
    }`}
  >
    <span class="row-marker absolute top-[8px] left-0 h-[14px] w-[3px] rounded-full bg-primary" />
    {game.icon ? (
      <img src={game.icon} class={`size-5 flex-none rounded-[4px] object-cover ${game.installed ? "" : "opacity-50"}`} />
    ) : (
      <span class="size-5 flex-none rounded-[4px] bg-wash" />
    )}
    <span class="min-w-0 flex-1 truncate">{game.name}</span>
    {game.favourite && <Star size={12} strokeWidth={1.75} class="flex-none text-star" />}
  </button>
));
