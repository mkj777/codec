import { Download, LoaderCircle, Play, Plus, UsersRound } from "lucide-preact";
import { memo, useEffect, useMemo, useRef, useState } from "react";
import { menuOn } from "./input";
import type { PictureTones } from "./native";
import { tell } from "./native";
import { Button, useDropsFocus, useWindowed } from "./parts";
import { ago, entry, favouritesFirst, isOnItsWay, story, unplayed } from "./shelf";
import { type Game, play, scan, set, share, useAnswer, useApp, useInstalling, useProgress, useReady } from "./store";

const INSET = 32;
const GAP = 24;
/** How wide a cover wants to be: next to nothing else, or below a row of larger ones. */
const LARGE = 204;
const SMALL = 148;
/** The first heading stands on the line of the window controls, so nothing above it is empty. */
const TOP = 54;
const BETWEEN = 68;
const FOOT = 32;

/** So many covers fit beside each other, and so tall is a row of them. */
function fit(width: number, target: number) {
  const columns = Math.max(1, Math.floor((width + GAP) / (target + GAP)));
  return { columns, row: (Math.max(1, width - GAP * (columns - 1)) / columns) * 1.5 + GAP };
}

export function Library() {
  const all = useReady();
  const answer = useAnswer();
  const behind = useApp((s) => s.game !== null);
  const ready = useApp((s) => s.ready);
  const asked = useApp((s) => s.choice ?? s.query);
  const begun = useApp((s) => s.begun);
  const installing = useInstalling();
  const [width, setWidth] = useState(0);
  const inner = width - INSET * 2;
  const large = fit(inner, LARGE);
  const { next, games } = useMemo(() => {
    if (answer) return { next: [], games: answer.games };
    const next = unplayed(all, begun).slice(0, large.columns);
    return { next, games: [
      ...all.filter((g) => !g.installed && isOnItsWay(g, installing)).sort(favouritesFirst),
      ...all.filter((g) => g.installed && !next.includes(g)).sort(favouritesFirst),
    ] };
  }, [all, answer, begun, installing, large.columns]);
  const { columns, row } = next.length ? fit(inner, SMALL) : large;
  const lead = TOP + (next.length ? large.row - GAP + BETWEEN : 0);
  const changes = useRef({ columns, count: 0 });
  if (width > 0 && changes.current.columns !== columns) {
    changes.current = { columns, count: changes.current.count + 1 };
  }
  const dip = changes.current.count > 1 ? `dip-${changes.current.count % 2}` : "";
  const rows = Math.ceil(games.length / columns);
  const shelf = useWindowed(rows, row, 1, lead);
  if (shelf.width !== width) setWidth(shelf.width);
  useEffect(() => {
    if (shelf.ref.current) shelf.ref.current.scrollTop = 0;
  }, [asked]);
  return (
    <div class={`reveal absolute inset-0 ${behind ? "" : "shown"}`} inert={behind}>
      <div ref={shelf.ref} onScroll={shelf.onScroll} class="h-full overflow-y-scroll">
        <div style={{ height: lead + rows * row - GAP + FOOT }} class="relative">
          {width > 0 && next.length > 0 && (
            <>
              <Heading top={14}>Not played yet</Heading>
              <Covers games={next} columns={large.columns} top={TOP} says={story} installing={installing} />
            </>
          )}
          {width > 0 && games.length > 0 && (
            <>
              <Heading top={lead - TOP + 14}>{answer?.name ?? "Installed games"}</Heading>
              <Covers
                class={dip}
                games={games.slice(shelf.first * columns, shelf.last * columns)}
                columns={columns}
                top={lead + shelf.first * row}
                slot={(i) => shelf.slot(shelf.first + Math.floor(i / columns)) * columns + (i % columns)}
                says={answer?.says}
                installing={installing}
              />
            </>
          )}
        </div>
      </div>
      {ready && !games.length && !next.length && (all.length ? <Nothing asked={!!answer} /> : <EmptyShelf />)}
    </div>
  );
}

const Heading = (props: { top: number; children: string }) => (
  <h2 class="absolute left-8 text-[16px] leading-6 font-bold" style={{ top: props.top }}>{props.children}</h2>
);

const Covers = (props: { games: Game[]; columns: number; top: number; class?: string; installing: Set<string>; slot?: (index: number) => number; says?: (g: Game) => string }) => (
  <div
    class={`absolute inset-x-8 grid ${props.class ?? ""}`}
    style={{ top: props.top, gridTemplateColumns: `repeat(${props.columns}, minmax(0, 1fr))`, gap: GAP }}
  >
    {props.games.map((game, i) => (
      <Cover key={props.slot?.(i) ?? game.id} game={game} says={props.says?.(game)} installing={!game.installed && isOnItsWay(game, props.installing)} />
    ))}
  </div>
);

const Nothing = (props: { asked: boolean }) => (
  <div class="absolute inset-0 flex items-center justify-center text-[15px] text-muted">
    {props.asked ? "Nothing found" : "None installed! Wow, do you even need me?"}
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

const RESTS = 120;
const arriving = new Set<() => void>();
let arrived = 0;
let waiting = false;

/** Runs once no further cover has come into view for a moment. */
function onceStill(run: () => void) {
  arrived = performance.now();
  if (!waiting) setTimeout(finish, RESTS);
  waiting = true;
  arriving.add(run);
  return () => void arriving.delete(run);
}

function finish() {
  const left = arrived + RESTS - performance.now();
  if (left > 1) return void setTimeout(finish, left);
  waiting = false;
  const all = [...arriving];
  arriving.clear();
  all.forEach((run) => run());
}

/**
 * Without `says` the cover tells about itself only under the pointer: when it was played, or where it can be had.
 * While the library rushes past, hundreds of covers come and go in a second. What only the pointer or the keyboard
 * brings out is added to those that stay.
 */
const Cover = memo(({ game, says, installing }: { game: Game; says?: string; installing: boolean }) => {
  const [finished, setFinished] = useState("");
  const isFinished = finished === game.id;
  const box = useDropsFocus<HTMLDivElement>(game.id);
  useEffect(() => onceStill(() => setFinished(game.id)), [game.id]);
  const hint = says || (!game.installed ? (game.family ? "Steam family" : game.source) : game.played ? ago(game.played) : story(game));
  return (
    <div ref={box} class={`cover ${game.installed ? "" : "away"}`} {...menuOn(game.id)}>
      <button aria-label={game.family ? `${game.name}, Steam family` : game.name} class="face" onClick={() => set({ game: game.id, overlay: null })}>
        <img key={game.id} src={game.cover!} data-fill onLoad={tint} />
      </button>
      {installing ? <Installing at={entry(game)} /> : hint && (says || isFinished) && <span class={`says ${says ? "always" : ""}`}>{hint}</span>}
      {game.family && <span class="family"><UsersRound size={14} strokeWidth={2} /></span>}
      {!installing && isFinished && <Go game={game} />}
    </div>
  );
});

/** Gives the cover the colour of its picture. */
function tint(e: Event) {
  const { accent } = e as PictureTones;
  if (accent) (e.target as Element).closest<HTMLElement>(".cover")?.style.setProperty("--art", accent);
}

function Installing({ at }: { at: string }) {
  const progress = useProgress(at);
  return <span class="says always">{progress ? `Installing ${share(progress)}` : "Installing"}</span>;
}

const ANSWER = 4000;

/** Starts the game without a detour over its page. The keyboard has the page for that. */
function Go({ game }: { game: Game }) {
  const [started, setStarted] = useState("");
  const busy = started === game.id;
  const failed = useApp((s) => s.failed === game.id);
  useEffect(() => {
    if (failed) setStarted("");
  }, [failed]);
  useEffect(() => {
    if (!busy) return;
    const timer = setTimeout(() => setStarted(""), ANSWER);
    return () => clearTimeout(timer);
  }, [busy]);
  const Icon = busy ? LoaderCircle : game.installed ? Play : Download;
  return (
    <button
      aria-label={`${game.installed ? "Play" : "Install"} ${game.name}`}
      tabIndex={-1}
      disabled={busy}
      class={`go ${busy ? "busy" : ""}`}
      onClick={() => {
        if (busy) return;
        setStarted(game.id);
        play(game.id);
      }}
    >
      <Icon size={17} strokeWidth={2} class={busy ? "spin" : ""} />
    </button>
  );
}
