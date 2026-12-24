import { ChevronLeft, Minus, PanelLeftOpen, Square, X } from "lucide-preact";
import { useEffect, useMemo, useState } from "react";
import { Details } from "./Details";
import { Library } from "./Library";
import { kept, windowAction } from "./native";
import { ContextMenu, FilterPopup, Options } from "./Overlays";
import { IconButton } from "./parts";
import { Rail } from "./Rail";
import { set, useApp } from "./store";

export function App() {
  const design = useApp((s) => s.design);
  const rail = useApp((s) => s.rail);
  useEffect(() => {
    document.documentElement.dataset.design = design;
  }, [design]);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        set((s) => (s.menu ? { menu: null } : s.panel ? { panel: null } : { game: null }));
      } else if (e.ctrlKey && e.key === "f" && useApp.getState().panel !== "options") {
        set({ rail: true, panel: null });
        document.getElementById("search")?.focus();
      }
    };
    addEventListener("keydown", onKey);
    return () => removeEventListener("keydown", onKey);
  }, []);
  return (
    <div class="relative flex h-full overflow-hidden">
      <Rail />
      <main
        class="relative z-0 min-w-0 flex-1"
        style={{ "--page": rail ? "calc(100vw - 240px)" : "100vw" }}
        onContextMenu={() => set((s) => (s.menu ? {} : { game: null }))}
      >
        <Library />
        <Details />
      </main>
      <Caption />
      <FilterPopup />
      <Options />
      <ContextMenu />
      <Launch />
    </div>
  );
}

/** One line of chrome over the page: back on the left, the window buttons on the right. */
function Caption() {
  const rail = useApp((s) => s.rail);
  const inGame = useApp((s) => s.game !== null);
  return (
    <div class={`absolute top-0 right-0 flex h-9 transition-[left] duration-[180ms] ease-out ${rail ? "left-60" : "left-0"}`} data-window="drag">
      <div class="flex items-center gap-1 pl-[10px]" data-window="page">
        {!rail && <IconButton icon={PanelLeftOpen} label="Open sidebar" class="h-[26px] w-7 text-ink-quiet" onClick={() => set({ rail: true })} />}
        {inGame && <IconButton icon={ChevronLeft} label="Back" class="h-[26px] w-7 text-ink-quiet" pulse onClick={() => set({ game: null })} />}
      </div>
      <div class="flex-1" />
      <CaptionButton part="page" label="Minimize" onClick={() => windowAction("minimize")}>
        <Minus size={14} strokeWidth={1.5} />
      </CaptionButton>
      <CaptionButton part="maximize" label="Maximize" onClick={() => windowAction("maximize")}>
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
      data-window={props.part}
      onClick={props.onClick}
      class={`flex h-9 w-[46px] items-center justify-center text-ink-soft transition-colors duration-150 ${props.close ? "hover:bg-[#c42b1c] hover:text-white" : "hover:bg-wash hover:text-ink"}`}
    >
      {props.children}
    </button>
  );
}

function Launch() {
  const games = useApp((s) => s.games);
  const [done, setDone] = useState(!!kept);
  const tiles = useMemo(() => games.filter((g) => g.installed && g.cover).slice(0, 9), [games]);
  useEffect(() => {
    if (!games.length) return;
    const timer = setTimeout(() => setDone(true), 2600);
    return () => clearTimeout(timer);
  }, [games.length > 0]);
  if (done) return null;
  return (
    <div class="launch absolute inset-0 flex items-center justify-center bg-canvas">
      <div class="mosaic relative grid grid-cols-[repeat(3,104px)] gap-3 overflow-hidden">
        {tiles.map((game, i) => (
          <img key={game.id} src={game.cover!} class="tile h-[156px] w-[104px] rounded-small object-cover" style={{ animationDelay: `${120 + i * 70}ms` }} />
        ))}
        <span class="sweep absolute inset-y-0 w-[2px] bg-primary" />
      </div>
      <h1 class="mark absolute text-[56px] leading-[67px] font-bold tracking-[-0.84px]">Codec</h1>
    </div>
  );
}
