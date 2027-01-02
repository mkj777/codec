import { Search, Star, X } from "lucide-preact";
import { memo, useEffect, useLayoutEffect, useMemo, useState } from "react";
import { Chip } from "./Franchise";
import { menuOn } from "./input";
import { MenuItem, Reveal, useDropsFocus, useWindowed } from "./parts";
import { choice, choices, entry, from, history, listed } from "./shelf";
import { configure, isModal, set, share, type Game, useAnswer, useApp, useInstalling, useProgress, useReady } from "./store";

const ROW = 32;
const USUAL = 240;

/** The search, and below it every game on this PC: the downloads, what was played, back through time, then what never was. */
export function Rail() {
  const covered = useApp(isModal);
  return (
    <aside id="rail" class="relative flex h-full w-(--sidebar) flex-none flex-col overflow-hidden bg-rail" inert={covered}>
      <header class="flex flex-none px-[10px] pt-[10px] pb-1" data-window="drag">
        <SearchField />
      </header>
      <History />
      <Choices />
    </aside>
  );
}

const widthNow = () => document.getElementById("rail")!.getBoundingClientRect().width;
const widen = (width: number) => document.documentElement.style.setProperty("--wanted", `${width}px`);
const keep = () => configure({ SidebarWidth: Math.round(widthNow()) });

/** The edge of the sidebar. Dragging it sets the width, a double click brings the usual one back; the styles hold the limits. */
export function Edge() {
  const covered = useApp(isModal);
  const width = useApp((s) => Number(s.settings.SidebarWidth) || USUAL);
  const [held, setHeld] = useState<number | null>(null);
  useLayoutEffect(() => widen(width), [width]);
  useLayoutEffect(() => {
    if (held === null) return;
    const release = () => {
      setHeld(null);
      keep();
    };
    const move = (e: MouseEvent) => (e.buttons ? widen(e.clientX - held) : release());
    document.addEventListener("mousemove", move);
    document.addEventListener("mouseup", release);
    return () => {
      document.removeEventListener("mousemove", move);
      document.removeEventListener("mouseup", release);
    };
  }, [held]);
  return (
    <div inert={covered} data-window="page">
      {held !== null && <div class="absolute inset-0 cursor-col-resize" />}
      <div
        role="separator"
        aria-orientation="vertical"
        aria-label="Width of the sidebar"
        aria-valuenow={width}
        tabIndex={0}
        class={`edge ${held === null ? "" : "held"}`}
        onMouseDown={(e) => {
          e.preventDefault();
          if (e.button === 0) setHeld(e.clientX - widthNow());
        }}
        onDblClick={() => configure({ SidebarWidth: USUAL })}
        onKeyDown={(e) => {
          const step = { ArrowLeft: -16, ArrowRight: 16 }[e.key];
          if (!step) return;
          e.stopPropagation();
          widen(widthNow() + step);
          requestAnimationFrame(keep);
        }}
      />
    </div>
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
    <Reveal open={open} class="absolute inset-x-[10px] top-[48px]">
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
  const installing = useInstalling();
  const chosen = useApp((s) => s.choice);
  const lines = useMemo(() => history(listed(ready, installing, chosen), new Date(), installing), [ready, installing, chosen]);
  const current = useApp((s) => s.game);
  const list = useWindowed(lines.length, ROW, 6);
  return (
    <div class="relative min-h-0 flex-1">
      <div ref={list.ref} onScroll={list.onScroll} class="h-full overflow-y-scroll px-[10px]">
        <div style={{ height: lines.length * ROW + 24, paddingTop: list.first * ROW }}>
          {lines.slice(list.first, list.last).map((line, i) =>
            typeof line === "string" ? (
              <h2 key={`heading ${list.slot(list.first + i)}`} class="flex h-8 items-end px-[7px] pb-[5px] text-[13px] leading-[18px] font-bold text-primary">
                {line}
              </h2>
            ) : (
              <Row key={list.slot(list.first + i)} game={line} on={line.id === current} />
            ),
          )}
        </div>
      </div>
      {!lines.length && <p class="absolute top-2 left-[17px] text-muted">Your games show up here.</p>}
      <div class="pointer-events-none absolute inset-x-0 bottom-0 h-10 bg-linear-to-t from-rail to-transparent" />
    </div>
  );
}

/** How far its launcher is with a game on its way. */
function Share({ at }: { at: string }) {
  const progress = useProgress(at);
  return progress ? <span class="flex-none text-[12px] text-muted">{share(progress)}</span> : null;
}

const Row = memo(({ game, on }: { game: Game; on: boolean }) => {
  const box = useDropsFocus<HTMLButtonElement>(game.id);
  return (
    <button
      ref={box}
      onClick={() => set({ game: game.id, overlay: null })}
      {...menuOn(game.id)}
      class={`relative mb-px flex h-[31px] w-full items-center gap-[10px] rounded-small pr-2 pl-[7px] transition-colors duration-[140ms] ${
        on ? "on bg-row-selected font-semibold text-ink" : `${game.installed ? "text-ink-soft" : "text-muted"} hover:bg-row-hover hover:text-ink`
      }`}
    >
      <span class="row-marker absolute top-[8px] left-0 h-[14px] w-[3px] rounded-full bg-primary" />
      {game.icon ? (
        <img key={game.icon} src={game.icon} class={`size-5 flex-none rounded-[4px] object-cover ${game.installed ? "" : "opacity-50"}`} />
      ) : (
        <span class="size-5 flex-none rounded-[4px] bg-wash" />
      )}
      <span data-own class="min-w-0 flex-1 truncate">{game.name}</span>
      {!game.installed && <Share at={entry(game)} />}
      {game.favourite && <Star size={12} strokeWidth={1.75} class="flex-none text-star" />}
    </button>
  );
});
