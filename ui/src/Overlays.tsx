import { ArrowDown, ArrowUp, Library, SlidersHorizontal, Star, StarOff, X } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useState } from "react";
import { IconButton, Reveal } from "./parts";
import { type Order, set, toggleFavourite, useApp, type View } from "./store";

const views: [View, string][] = [["all", "All"], ["installed", "Installed"], ["recent", "Recent"]];
const orders: [Order, string][] = [["name", "Alphabetic"], ["size", "Folder size"], ["added", "Date added"]];

export function FilterPopup() {
  const { panel, view, order, descending, sources, games } = useApp();
  const known = [...new Set(games.map((g) => g.source))].sort();
  return (
    <>
      {panel === "filter" && <div class="absolute inset-0" onClick={() => set({ panel: null })} />}
      <Reveal
        open={panel === "filter"}
        rise
        class="absolute top-[82px] left-[201px] w-[300px] rounded-medium border border-line bg-raised p-[10px] shadow-[0_18px_44px_#00000080]"
      >
        <Heading>View</Heading>
        {views.map(([id, name]) => (
          <MenuItem key={id} on={view === id} onClick={() => set({ view: id })}>
            {name}
          </MenuItem>
        ))}
        <Heading>Sort</Heading>
        {orders.flatMap(([id, name]) =>
          [false, true].map((down) => (
            <MenuItem
              key={id + down}
              on={order === id && descending === down}
              onClick={() => set({ order: id, descending: down })}
            >
              {name}
              {down ? <ArrowUp size={12} strokeWidth={1.75} /> : <ArrowDown size={12} strokeWidth={1.75} />}
            </MenuItem>
          )),
        )}
        <Heading>Source</Heading>
        <div class="flex gap-[6px] pb-1">
          {known.map((name) => (
            <button
              key={name}
              onClick={() =>
                set({ sources: sources.includes(name) ? sources.filter((s) => s !== name) : [...sources, name] })
              }
              class={`h-[30px] rounded-small border px-[10px] text-[12.5px] font-semibold transition-colors duration-150 ${
                sources.includes(name) ? "border-primary-line bg-row-selected text-ink" : "border-line text-muted hover:border-line-strong hover:text-ink"
              }`}
            >
              {name}
            </button>
          ))}
        </div>
      </Reveal>
    </>
  );
}

const Heading = (props: { children: ComponentChildren }) => (
  <div class="px-2 pt-2 pb-1 text-[12px] leading-4 text-muted first:pt-0">{props.children}</div>
);

const MenuItem = (props: { on?: boolean; onClick: () => void; children: ComponentChildren }) => (
  <button
    onClick={props.onClick}
    class={`flex h-[31px] w-full items-center gap-2 rounded-small px-2 transition-colors duration-[140ms] ${
      props.on ? "bg-wash-selected font-semibold text-ink" : "text-muted hover:bg-wash hover:text-ink"
    }`}
  >
    {props.children}
  </button>
);

export function ContextMenu() {
  const menu = useApp((s) => s.menu);
  const game = useApp((s) => s.games.find((g) => g.id === s.menu?.game));
  const [at, setAt] = useState(menu);
  if (menu && menu !== at) setAt(menu);
  return (
    <>
      {menu && <div class="absolute inset-0" onClick={() => set({ menu: null })} onContextMenu={() => set({ menu: null })} />}
      <Reveal open={!!menu} class="absolute" rise>
        <div
          class="w-[210px] rounded-medium border border-line bg-raised p-[6px] shadow-[0_18px_44px_#00000080]"
          style={{ position: "absolute", left: at?.x ?? 0, top: at?.y ?? 0 }}
        >
          {game && (
            <MenuItem onClick={() => toggleFavourite(game.id)}>
              {game.favourite ? <StarOff size={14} strokeWidth={1.75} /> : <Star size={14} strokeWidth={1.75} />}
              {game.favourite ? "Remove from favourites" : "Add to favourites"}
            </MenuItem>
          )}
        </div>
      </Reveal>
    </>
  );
}

const steamMark =
  "M11.979 0C5.678 0 .511 4.86.022 11.037l6.432 2.658c.545-.371 1.203-.59 1.912-.59.063 0 .125.004.188.006l2.861-4.142V8.91c0-2.495 2.028-4.524 4.524-4.524 2.494 0 4.524 2.031 4.524 4.527s-2.03 4.525-4.524 4.525h-.105l-4.076 2.911c0 .052.004.105.004.159 0 1.875-1.515 3.396-3.39 3.396-1.635 0-3.016-1.173-3.331-2.727L.436 15.27C1.862 20.307 6.486 24 11.979 24c6.627 0 11.999-5.373 11.999-12S18.605 0 11.979 0zM7.54 18.21l-1.473-.61c.262.543.714.999 1.314 1.25 1.297.539 2.793-.076 3.332-1.375.263-.63.264-1.319.005-1.949s-.75-1.121-1.377-1.383c-.624-.26-1.29-.249-1.878-.03l1.523.63c.956.4 1.409 1.5 1.009 2.455-.397.957-1.497 1.41-2.454 1.012H7.54zm11.415-9.303c0-1.662-1.353-3.015-3.015-3.015-1.665 0-3.015 1.353-3.015 3.015 0 1.665 1.35 3.015 3.015 3.015 1.663 0 3.015-1.35 3.015-3.015zm-5.273-.005c0-1.252 1.013-2.266 2.265-2.266 1.249 0 2.266 1.014 2.266 2.266 0 1.251-1.017 2.265-2.266 2.265-1.253 0-2.265-1.014-2.265-2.265z";
const SteamMark = ({ size }: { size: number }) => (
  <svg width={size} height={size} viewBox="0 0 24 24" fill="currentColor">
    <path d={steamMark} />
  </svg>
);

const tabs = [
  ["library", "Library", <Library size={14} strokeWidth={1.75} />],
  ["steam", "Steam", <SteamMark size={14} />],
  ["app", "App", <SlidersHorizontal size={14} strokeWidth={1.75} />],
] as const;

export function Options() {
  const open = useApp((s) => s.panel === "options");
  const design = useApp((s) => s.design);
  const [tab, setTab] = useState<(typeof tabs)[number][0]>("library");
  const close = () => set({ panel: null });
  return (
    <Reveal open={open} class="absolute inset-0 flex items-center justify-center bg-scrim">
      <div class="absolute inset-0" onClick={close} />
      <div class="relative flex h-[480px] w-[440px] flex-col rounded-large border border-line bg-raised shadow-[0_24px_60px_#00000080]">
        <header class="flex items-center justify-between px-6 pt-[22px] pb-3">
          <h2 class="text-[21px] leading-8 font-bold tracking-[-0.3px]">Options</h2>
          <IconButton icon={X} label="Close" onClick={close} />
        </header>
        <nav class="flex border-b border-line px-[6px]">
          {tabs.map(([id, name, icon]) => (
            <button
              key={id}
              onClick={() => setTab(id)}
              class={`relative flex h-11 flex-1 items-center justify-center gap-2 transition-colors duration-150 ${tab === id ? "on text-ink" : "text-muted hover:text-ink"}`}
            >
              {icon}
              {name}
              <span class="tab-line absolute bottom-[11px] h-[2px] w-[76px] rounded-full bg-primary" />
            </button>
          ))}
        </nav>
        <div class="flex-1 overflow-y-auto py-2">
          {tab === "library" && (
            <>
              <Setting name="Add games" note="Pick a game's executable." action />
              <Setting name="Scan for games" note="Search this PC for installed games." action />
            </>
          )}
          {tab === "steam" && (
            <>
              <Setting name="Connected" note="Your Steam library is up to date." />
              <Setting name="Sync now" action />
              <Setting name="Launch Steam quietly" note="Steam stays in the background when a game starts.">
                <Switch on />
              </Setting>
              <Setting name="Disconnect" action />
            </>
          )}
          {tab === "app" && (
            <>
              <Setting name="Scan on startup">
                <Switch on />
              </Setting>
              <Setting name="Close to tray">
                <Switch />
              </Setting>
              <Setting name="Design">
                <div class="flex rounded-medium bg-wash p-[3px]">
                  {(["codec", "classic"] as const).map((id) => (
                    <button
                      key={id}
                      onClick={() => set({ design: id })}
                      class={`h-[26px] rounded-[7px] px-3 text-[12.5px] font-semibold transition-colors duration-150 ${design === id ? "bg-primary text-on-primary" : "text-muted hover:text-ink"}`}
                    >
                      {id === "codec" ? "Codec" : "Classic"}
                    </button>
                  ))}
                </div>
              </Setting>
              <Setting name="Check for updates" action />
              <Setting name="Reset Codec" note="Removes your library from this PC." action />
            </>
          )}
        </div>
        <footer class="px-6 pb-5 text-[12px] text-muted">Prototype with sample data</footer>
      </div>
    </Reveal>
  );
}

function Setting(props: { name: string; note?: string; action?: boolean; children?: ComponentChildren }) {
  return (
    <div
      class={`flex min-h-11 items-center justify-between gap-4 px-6 py-[6px] ${props.action ? "transition-colors duration-150 hover:bg-wash active:bg-wash-press" : ""}`}
    >
      <div>
        <div class="leading-5 font-semibold">{props.name}</div>
        {props.note && <div class="text-[12px] leading-4 text-muted">{props.note}</div>}
      </div>
      {props.children}
    </div>
  );
}

function Switch(props: { on?: boolean }) {
  const [on, setOn] = useState(!!props.on);
  return (
    <button class={`switch flex-none ${on ? "on" : ""}`} onClick={() => setOn(!on)}>
      <span />
    </button>
  );
}
