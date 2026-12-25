import { ChevronLeft, Minus, PanelLeftOpen, Square, X } from "lucide-preact";
import { useEffect, useMemo, useState } from "react";
import { Details } from "./Details";
import { Library } from "./Library";
import { walk } from "./input";
import { kept, windowAction } from "./native";
import { Notices } from "./notices";
import { Options } from "./Options";
import { ContextMenu, FilterPopup, Resetting } from "./Overlays";
import { IconButton, Tip } from "./parts";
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
        if (search && document.activeElement === search && !state.menu && !state.panel) {
          if (state.query) set({ query: "" });
          else search.blur();
        } else back();
      } else if (e.key === "Backspace" && document.activeElement !== document.getElementById("search")) {
        back();
      } else if (e.ctrlKey && e.key === "f" && !state.overlay && !state.welcome && (!state.panel || state.panel === "filter")) {
        if (state.settings.IsSidebarCollapsed) configure({ IsSidebarCollapsed: false });
        set({ panel: null });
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
      <FilterPopup />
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

/** One line of chrome over the page: back on the left, the window buttons on the right. */
function Caption() {
  const rail = useApp((s) => !s.settings.IsSidebarCollapsed || s.welcome !== null);
  const welcome = useApp((s) => s.welcome !== null);
  const inGame = useApp((s) => s.game !== null);
  return (
    <div
      class={`absolute top-0 right-0 flex h-9 transition-[left] duration-[180ms] ease-out ${rail && !welcome ? "left-60" : "left-0"}`}
      data-window="drag"
    >
      <div class="flex items-center gap-1 pl-[10px]" data-window="page">
        {!rail && (
          <IconButton
            icon={PanelLeftOpen}
            label="Show the sidebar"
            class="h-[26px] w-7 text-ink-quiet"
            onClick={() => configure({ IsSidebarCollapsed: false })}
          />
        )}
        {inGame && (
          <IconButton
            icon={ChevronLeft}
            label="Back to the library"
            class="h-[26px] w-7 text-ink-quiet"
            pulse
            onClick={() => set({ game: null, overlay: null })}
          />
        )}
      </div>
      <div class="flex-1" />
      <CaptionButton part="page" label="Minimize" onClick={() => windowAction("minimize")}>
        <Minus size={14} strokeWidth={1.5} />
      </CaptionButton>
      <CaptionButton part="maximize" label="Maximize or restore" onClick={() => windowAction("maximize")}>
        <Square size={11} strokeWidth={1.75} />
      </CaptionButton>
      <CaptionButton part="page" label="Close" close onClick={() => windowAction("close")}>
        <X size={14} strokeWidth={1.5} />
      </CaptionButton>
    </div>
  );
}

function CaptionButton(props: { part: string; label: string; close?: boolean; onClick: () => void; children: preact.ComponentChildren }) {
  return (
    <button
      aria-label={props.label}
      data-tip={props.label}
      data-window={props.part}
      tabIndex={-1}
      onClick={props.onClick}
      class={`flex h-9 w-[46px] items-center justify-center text-ink-soft transition-colors duration-150 ${props.close ? "hover:bg-[#c42b1c] hover:text-white" : "hover:bg-wash hover:text-ink"}`}
    >
      {props.children}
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
