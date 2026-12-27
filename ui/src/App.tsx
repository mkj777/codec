import { ChevronLeft, Minus, PanelLeftOpen, Settings, Square, X } from "lucide-preact";
import { useEffect, useMemo, useState } from "react";
import { Details } from "./Details";
import { Library } from "./Library";
import { walk } from "./input";
import { kept, windowAction } from "./native";
import { Notices } from "./notices";
import { Options } from "./Options";
import { ContextMenu, Resetting } from "./Overlays";
import { Tip } from "./parts";
import { Question } from "./popup";
import { Rail } from "./Rail";
import { back, configure, isModal, maintain, set, useApp } from "./store";
import { Welcome } from "./Welcome";

export function App() {
  const theme = useApp((s) => s.settings.Theme);
  const rail = useApp((s) => !s.settings.IsSidebarCollapsed);
  const welcome = useApp((s) => s.welcome);
  const hidden = useApp((s) => s.hidden);
  const covered = useApp(isModal);
  const asked = useApp((s) => s.question !== null || s.resetting);
  useEffect(() => {
    document.documentElement.dataset.design = theme === "Codec" ? "codec" : "classic";
  }, [theme]);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const state = useApp.getState();
      if (e.key === "Escape") {
        const search = document.getElementById("search") as HTMLInputElement | null;
        if (search && document.activeElement === search && !state.menu) {
          if (state.query || state.choice) set({ query: "", choice: null });
          else {
            set({ panel: null });
            search.blur();
          }
        } else {
          back();
          if (state.panel === "search" && !state.menu) search?.focus();
        }
      } else if (e.key === "Backspace" && document.activeElement !== document.getElementById("search")) {
        back();
      } else if (e.ctrlKey && e.key === "f" && !state.overlay && !state.welcome && state.panel !== "options") {
        if (state.settings.IsSidebarCollapsed) configure({ IsSidebarCollapsed: false });
        set({ panel: "search" });
        document.getElementById("search")?.focus();
      } else if (!e.ctrlKey && !e.altKey && state.overlay !== "media") walk(e.key);
    };
    addEventListener("keydown", onKey);
    return () => removeEventListener("keydown", onKey);
  }, []);
  if (hidden) return null;
  return (
    <div class="relative flex h-full overflow-hidden">
      <Rail />
      <main
        class="relative z-0 min-w-0 flex-1"
        inert={covered}
        style={{ "--page": rail ? "calc(100vw - 240px)" : "100vw" }}
        onContextMenu={() => !useApp.getState().menu && back()}
      >
        <Library />
        <Details />
      </main>
      {welcome && <Welcome />}
      <Caption />
      <Options />
      <ContextMenu />
      {!welcome && <Notices inert={asked} />}
      <Question />
      <Resetting />
      <Launch />
      <Tip />
    </div>
  );
}

/** What floats over the top edge: the way back on the left, everything about the window on the right. */
function Caption() {
  const welcome = useApp((s) => s.welcome !== null);
  const rail = useApp((s) => !s.settings.IsSidebarCollapsed);
  const inGame = useApp((s) => s.game !== null);
  return (
    <div
      class={`absolute top-0 right-0 flex h-[42px] items-end transition-[left] duration-[180ms] ease-out ${rail && !welcome ? "left-60" : "left-0"}`}
      data-window="drag"
    >
      {!welcome && (
        <div class="flex gap-2 pl-3">
          {!rail && (
            <span class="capsule">
              <Chrome label="Show the sidebar" onClick={() => configure({ IsSidebarCollapsed: false })}>
                <PanelLeftOpen size={15} strokeWidth={1.75} />
              </Chrome>
            </span>
          )}
          {inGame && (
            <span class="capsule">
              <Chrome label="Back to the library" onClick={() => set({ game: null, overlay: null })}>
                <ChevronLeft size={17} strokeWidth={1.75} />
              </Chrome>
            </span>
          )}
        </div>
      )}
      <div class="flex-1" />
      <div class="capsule mr-3">
        {!welcome && (
          <>
            <Chrome label="Options" onClick={() => set({ panel: "options" })}>
              <Settings size={15} strokeWidth={1.75} />
            </Chrome>
            <span class="mx-1 h-3 w-px bg-line-strong" />
          </>
        )}
        <Chrome label="Minimize" still onClick={() => windowAction("minimize")}>
          <Minus size={15} strokeWidth={2} />
        </Chrome>
        <Chrome label="Maximize or restore" still part="maximize" onClick={() => windowAction("maximize")}>
          <Square size={11} strokeWidth={2.5} />
        </Chrome>
        <Chrome label="Close" still close onClick={() => windowAction("close")}>
          <X size={15} strokeWidth={2} />
        </Chrome>
      </div>
    </div>
  );
}

/** A round button in a capsule. It answers up to the edge of the window, although only the circle is drawn. */
function Chrome(props: { label: string; part?: "maximize"; close?: boolean; still?: boolean; onClick: () => void; children: preact.ComponentChildren }) {
  return (
    <button
      aria-label={props.label}
      data-tip={props.label}
      data-window={props.part ?? "page"}
      tabIndex={props.still ? -1 : undefined}
      onClick={props.onClick}
      class={`chrome ${props.close ? "close" : ""}`}
    >
      <span>{props.children}</span>
    </button>
  );
}

let seen = !!kept;

const LAUNCH_AT_LEAST = 2200;
const LAUNCH_AT_LEAST_STILL = 450;
const LAUNCH_LEAVES = 300;

/** Covers the start until both the sequence has played and the library is there. */
function Launch() {
  const games = useApp((s) => s.games);
  const ready = useApp((s) => s.ready);
  const still = useApp((s) => s.still);
  const [played, setPlayed] = useState(seen);
  const [gone, setGone] = useState(seen);
  const tiles = useMemo(() => games.filter((g) => g.installed && !g.hidden && g.cover).slice(0, 9), [ready]);
  useEffect(() => {
    if (!ready || played) return;
    const timer = setTimeout(() => setPlayed(true), still ? LAUNCH_AT_LEAST_STILL : LAUNCH_AT_LEAST);
    return () => clearTimeout(timer);
  }, [ready]);
  useEffect(() => {
    if (!played || gone) return;
    const timer = setTimeout(() => {
      setGone(true);
      seen = true;
      maintain();
    }, still ? 0 : LAUNCH_LEAVES);
    return () => clearTimeout(timer);
  }, [played]);
  if (gone) return null;
  return (
    <div class={`launch ${played ? "leaving" : ""} absolute inset-0 flex items-center justify-center bg-canvas`} data-window="drag">
      <div class="mosaic relative grid grid-cols-[repeat(3,104px)] gap-3 overflow-hidden">
        {tiles.map((game, i) => (
          <img key={game.id} src={game.cover!} class="tile h-[156px] w-[104px] rounded-small object-cover" style={{ animationDelay: `${120 + i * 70}ms` }} />
        ))}
        {tiles.length > 0 && <span class="sweep absolute inset-y-0 w-[2px] bg-primary" />}
      </div>
      <h1 class="mark absolute text-[56px] leading-[67px] font-bold tracking-[-0.84px]">Codec</h1>
    </div>
  );
}
