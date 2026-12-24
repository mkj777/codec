import { ArrowDown, ArrowUp, ChevronDown, Library, SlidersHorizontal, Star, StarOff, X } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useEffect, useMemo, useState } from "react";
import { SteamCode } from "./Code";
import { Chip } from "./Franchise";
import { tell, windowAction } from "./native";
import { Button, Hairline, IconButton, MenuItem, openLink, Reveal } from "./parts";
import {
  configure, connectSteam, isConnected, restore, scan, type Settings, set, toggleFavourite, useApp, useReady, type View,
} from "./store";

const views: [View, string][] = [["all", "All"], ["installed", "Installed"], ["recent", "Recent"]];
const orders = ["Alphabetic", "Alphabetic", "Folder size", "Folder size", "Date added", "Date added"];

export function FilterPopup() {
  const { panel, view, sources } = useApp();
  const sort = useApp((s) => s.settings.SelectedSortIndex ?? 0);
  const ready = useReady();
  const known = useMemo(() => [...new Set(ready.map((g) => g.source))].sort(), [ready]);
  return (
    <>
      {panel === "filter" && <div class="absolute inset-0" onClick={() => set({ panel: null })} />}
      <Reveal
        open={panel === "filter"}
        layer
        rise
        class="absolute top-[82px] left-[201px] w-[300px] rounded-medium border border-line bg-raised p-[10px] shadow-[0_18px_44px_#00000080]"
      >
        <Heading>View</Heading>
        {views.map(([id, name]) => (
          <MenuItem key={id} on={view === id} first={view === id} onClick={() => set({ view: id })}>
            {name}
          </MenuItem>
        ))}
        <Heading>Sort</Heading>
        {orders.map((name, i) => (
          <MenuItem key={i} on={sort === i} onClick={() => configure({ SelectedSortIndex: i })}>
            {name}
            {i % 2 ? <ArrowUp size={12} strokeWidth={1.75} /> : <ArrowDown size={12} strokeWidth={1.75} />}
          </MenuItem>
        ))}
        {known.length > 1 && (
          <>
            <Heading>Source</Heading>
            <div class="flex flex-wrap gap-[6px] pb-1">
              {known.map((name) => {
                const on = sources.includes(name);
                return (
                  <Chip key={name} on={on} onClick={() => set({ sources: on ? sources.filter((s) => s !== name) : [...sources, name] })}>
                    {name}
                  </Chip>
                );
              })}
            </div>
          </>
        )}
      </Reveal>
    </>
  );
}

const Heading = (props: { children: ComponentChildren }) => (
  <div class="px-2 pt-2 pb-1 text-[12px] leading-4 text-muted first:pt-0">{props.children}</div>
);

const MENU = { width: 210, height: 46 };

export function ContextMenu() {
  const menu = useApp((s) => s.menu);
  const game = useApp((s) => s.games.find((g) => g.id === s.menu?.game));
  const [last, setLast] = useState({ menu, game });
  if (menu && game && (menu !== last.menu || game !== last.game)) setLast({ menu, game });
  const shown = last.game;
  const left = Math.min(last.menu?.x ?? 0, innerWidth - MENU.width - 8);
  const top = Math.min(last.menu?.y ?? 0, innerHeight - MENU.height - 8);
  return (
    <>
      {menu && <div class="absolute inset-0" onClick={() => set({ menu: null })} onContextMenu={() => set({ menu: null })} />}
      <Reveal open={!!menu} layer class="absolute" rise>
        <div class="absolute w-[210px] rounded-medium border border-line bg-raised p-[6px] shadow-[0_18px_44px_#00000080]" style={{ left, top }}>
          {shown && (
            <MenuItem onClick={() => toggleFavourite(shown)}>
              {shown.favourite ? <StarOff size={14} strokeWidth={1.75} /> : <Star size={14} strokeWidth={1.75} />}
              {shown.favourite ? "Remove from favourites" : "Add to favourites"}
            </MenuItem>
          )}
        </div>
      </Reveal>
    </>
  );
}

/** Asked once, the first time the window is closed. */
export function Closing() {
  const open = useApp((s) => s.panel === "closing");
  const answer = (stay: boolean) => {
    configure({ CloseToTray: stay });
    set({ panel: null });
    windowAction("close");
  };
  return (
    <Reveal open={open} layer class="absolute inset-0 flex items-center justify-center bg-scrim">
      <div class="flex w-[360px] flex-col gap-2 rounded-large border border-line bg-raised p-6 shadow-[0_24px_60px_#00000080]">
        <h2 class="text-[18px] leading-6 font-bold">Keep Codec open?</h2>
        <p class="text-muted">Codec can stay in the tray when you close the window.</p>
        <div class="mt-3 flex gap-2">
          <Button kind="primary" onClick={() => answer(true)}>Keep open</Button>
          <Button onClick={() => answer(false)}>Close Codec</Button>
        </div>
      </div>
    </Reveal>
  );
}

export function Resetting() {
  if (!useApp((s) => s.resetting)) return null;
  return (
    <div class="absolute inset-0 flex flex-col items-center justify-center gap-1 bg-canvas">
      <h2 class="text-[24px] leading-8 font-bold">Your data is being deleted</h2>
      <p class="text-muted">Codec will restart with a clean slate.</p>
    </div>
  );
}

const steamMark =
  "M11.979 0C5.678 0 .511 4.86.022 11.037l6.432 2.658c.545-.371 1.203-.59 1.912-.59.063 0 .125.004.188.006l2.861-4.142V8.91c0-2.495 2.028-4.524 4.524-4.524 2.494 0 4.524 2.031 4.524 4.527s-2.03 4.525-4.524 4.525h-.105l-4.076 2.911c0 .052.004.105.004.159 0 1.875-1.515 3.396-3.39 3.396-1.635 0-3.016-1.173-3.331-2.727L.436 15.27C1.862 20.307 6.486 24 11.979 24c6.627 0 11.999-5.373 11.999-12S18.605 0 11.979 0zM7.54 18.21l-1.473-.61c.262.543.714.999 1.314 1.25 1.297.539 2.793-.076 3.332-1.375.263-.63.264-1.319.005-1.949s-.75-1.121-1.377-1.383c-.624-.26-1.29-.249-1.878-.03l1.523.63c.956.4 1.409 1.5 1.009 2.455-.397.957-1.497 1.41-2.454 1.012H7.54zm11.415-9.303c0-1.662-1.353-3.015-3.015-3.015-1.665 0-3.015 1.353-3.015 3.015 0 1.665 1.35 3.015 3.015 3.015 1.663 0 3.015-1.35 3.015-3.015zm-5.273-.005c0-1.252 1.013-2.266 2.265-2.266 1.249 0 2.266 1.014 2.266 2.266 0 1.251-1.017 2.265-2.266 2.265-1.253 0-2.265-1.014-2.265-2.265z";
const gitHubMark =
  "M12 .297c-6.63 0-12 5.373-12 12 0 5.303 3.438 9.8 8.205 11.385.6.113.82-.258.82-.577 0-.285-.01-1.04-.015-2.04-3.338.724-4.042-1.61-4.042-1.61C4.422 18.07 3.633 17.7 3.633 17.7c-1.087-.744.084-.729.084-.729 1.205.084 1.838 1.236 1.838 1.236 1.07 1.835 2.809 1.305 3.495.998.108-.776.417-1.305.76-1.605-2.665-.3-5.466-1.332-5.466-5.93 0-1.31.465-2.38 1.235-3.22-.135-.303-.54-1.523.105-3.176 0 0 1.005-.322 3.3 1.23.96-.267 1.98-.399 3-.405 1.02.006 2.04.138 3 .405 2.28-1.552 3.285-1.23 3.285-1.23.645 1.653.24 2.873.12 3.176.765.84 1.23 1.91 1.23 3.22 0 4.61-2.805 5.625-5.475 5.92.42.36.81 1.096.81 2.22 0 1.606-.015 2.896-.015 3.286 0 .315.21.69.825.57C20.565 22.092 24 17.592 24 12.297c0-6.627-5.373-12-12-12";
const Mark = (props: { path: string; size: number }) => (
  <svg width={props.size} height={props.size} viewBox="0 0 24 24" fill="currentColor">
    <path d={props.path} />
  </svg>
);
export const SteamMark = ({ size }: { size: number }) => <Mark path={steamMark} size={size} />;
const GitHubMark = ({ size }: { size: number }) => <Mark path={gitHubMark} size={size} />;

const tabs = [
  ["library", "Library", <Library size={14} strokeWidth={1.75} />],
  ["steam", "Steam", <SteamMark size={14} />],
  ["app", "App", <SlidersHorizontal size={14} strokeWidth={1.75} />],
] as const;

export function Options() {
  const open = useApp((s) => s.panel === "options");
  useEffect(() => {
    if (!open) return;
    return () => {
      set({ question: null });
      if (useApp.getState().steam.waiting) tell("core", { do: "steam-cancel" });
    };
  }, [open]);
  return (
    <Reveal open={open} layer class="absolute inset-0 flex items-center justify-center bg-scrim">
      <Surface />
    </Reveal>
  );
}

function Surface() {
  const asked = useApp((s) => s.question !== null);
  const version = useApp((s) => s.version);
  const [tab, setTab] = useState<(typeof tabs)[number][0]>("library");
  const close = () => set({ panel: null });
  return (
    <>
      <div class="absolute inset-0" onClick={close} />
      <div
        inert={asked}
        class="relative flex h-[480px] max-h-[calc(100%-64px)] w-[440px] flex-col rounded-large border border-line bg-raised shadow-[0_24px_60px_#00000080]"
      >
        <header class="flex items-center justify-between px-6 pt-[22px] pb-3">
          <h2 class="text-[21px] leading-8 font-bold tracking-[-0.3px]">Options</h2>
          <IconButton icon={X} label="Close" onClick={close} />
        </header>
        <nav class="flex border-b border-line px-[6px]">
          {tabs.map(([id, name, icon]) => (
            <button
              key={id}
              role="tab"
              aria-selected={tab === id}
              data-first={tab === id || undefined}
              onClick={() => setTab(id)}
              class={`relative flex h-11 flex-1 items-center justify-center gap-2 transition-colors duration-150 ${tab === id ? "on text-ink" : "text-muted hover:text-ink"}`}
            >
              {icon}
              {name}
              <span class="tab-line absolute bottom-[11px] h-[2px] w-[76px] rounded-full bg-primary" />
            </button>
          ))}
        </nav>
        <div key={tab} class="min-h-0 flex-1 overflow-y-auto py-2">
          {tab === "library" && <LibraryTab />}
          {tab === "steam" && <SteamTab />}
          {tab === "app" && <AppTab />}
        </div>
        <footer class="flex items-center justify-between py-3 pr-4 pl-6 text-[12px] text-muted">
          <span>{version ? `Codec ${version}` : "Development build"}</span>
          <IconButton icon={GitHubMark} label="Codec on GitHub" class="h-[26px] w-7 hover:text-ink" onClick={() => openLink("https://github.com/mkj777/codec")} />
        </footer>
      </div>
      <Question />
    </>
  );
}

const questions = {
  disconnect: {
    title: "Disconnect Steam?",
    text: "Steam-owned games will be hidden until you connect again.",
    yes: "Disconnect",
    answer: () => {
      set({ question: null });
      tell("core", { do: "steam-leave" });
    },
  },
  reset: {
    title: "Reset Codec?",
    text: "Library, artwork, settings, logs, and Steam sign-in will be removed.",
    yes: "Reset",
    answer: () => {
      set({ resetting: true, panel: null, game: null });
      tell("reset");
    },
  },
};

const raise = (name: keyof typeof questions) => (e: MouseEvent) => {
  const row = (e.currentTarget as Element).closest("[data-row]")!.getBoundingClientRect();
  set({ question: { name, top: row.top - innerHeight / 2 } });
};

/** A card beside Options, so that no row moves. Only its buttons answer; a click elsewhere takes the question back. */
function Question() {
  const question = useApp((s) => s.question);
  const [last, setLast] = useState(question);
  if (question && question !== last) setLast(question);
  const { title, text, yes, answer } = questions[last?.name ?? "reset"];
  const dismiss = () => set({ question: null });
  return (
    <>
      {question && <div class="absolute inset-0" onClick={dismiss} />}
      <Reveal open={!!question} layer class="pointer-events-none absolute inset-0">
        <div
          class="pointer-events-auto absolute flex w-[252px] flex-col gap-3 rounded-medium border border-line bg-raised p-4 shadow-[0_18px_44px_#00000080]"
          style={{ left: "calc(50% + 232px)", top: `calc(50% + ${last?.top ?? 0}px)` }}
        >
          <span class="font-semibold">{title}</span>
          <span class="text-[12px] leading-4 text-muted">{text}</span>
          <div class="flex gap-3">
            <Button kind="primary" onClick={answer}>{yes}</Button>
            <Button kind="text" first onClick={dismiss}>Cancel</Button>
          </div>
        </div>
      </Reveal>
    </>
  );
}

function LibraryTab() {
  const busy = useApp((s) => s.importing.active);
  const games = useApp((s) => s.games);
  const [open, setOpen] = useState(false);
  const hidden = useMemo(() => games.filter((g) => g.hidden).sort((a, b) => (a.key < b.key ? -1 : 1)), [games]);
  return (
    <>
      <Setting name="Add games" note="Pick a game's executable." disabled={busy} onClick={() => tell("pick", { what: "game" })} />
      <Setting name="Scan for games" note="Search this PC for installed games." disabled={busy} onClick={scan} />
      {hidden.length > 0 && (
        <>
          <Setting name="Hidden and ignored" note={hidden.length === 1 ? "1 game" : `${hidden.length} games`} onClick={() => setOpen(!open)}>
            <ChevronDown size={16} strokeWidth={1.75} class={`text-muted transition-transform duration-150 ${open ? "rotate-180" : ""}`} />
          </Setting>
          {open && hidden.map((game) => (
            <div key={game.id} class="flex h-9 items-center justify-between gap-4 pr-4 pl-6">
              <span class="min-w-0 flex-1 truncate">{game.name}</span>
              <Button kind="text" onClick={() => restore(game)}>Restore</Button>
            </div>
          ))}
        </>
      )}
    </>
  );
}

function SteamTab() {
  const steam = useApp((s) => s.steam);
  const connected = useApp(isConnected);
  const account = useApp((s) => s.settings.SteamAccountName);
  return (
    <>
      <Setting name="Steam" note={connected ? `Connected as ${account}` : steam.waiting ? undefined : "Not connected"}>
        {connected ? (
          <div class="flex gap-2">
            <Button disabled={steam.busy} onClick={() => tell("core", { do: "steam" })}>{steam.busy ? "Syncing..." : "Sync now"}</Button>
            <Button kind="text" onClick={raise("disconnect")}>Disconnect</Button>
          </div>
        ) : (
          !steam.waiting && (
            <Button onClick={connectSteam}>
              <SteamMark size={14} />
              Connect
            </Button>
          )
        )}
      </Setting>
      {steam.busy && !steam.waiting && <Hairline share={steam.share} class="mx-6" />}
      {steam.waiting && (
        <div class="py-2">
          <SteamCode side={180} />
        </div>
      )}
      <Toggle name="Launch Steam quietly" note="Start Steam without its window." setting="LaunchSteamSilent" />
    </>
  );
}

const designs = ["Codec", "Classic"] as const;

function AppTab() {
  const theme = useApp((s) => s.settings.Theme ?? "Codec");
  const version = useApp((s) => s.version);
  return (
    <>
      <Toggle name="Scan on startup" note="Look for new games when Codec opens." setting="ScanOnStartup" />
      <Toggle name="Close to tray" note="Keep running when the window closes." setting="CloseToTray" />
      <Setting name="Design">
        <div class="flex rounded-medium bg-wash p-[3px]">
          {designs.map((name) => (
            <button
              key={name}
              onClick={() => configure({ Theme: name })}
              class={`h-[26px] rounded-[7px] px-3 text-[12.5px] font-semibold transition-colors duration-150 ${theme === name ? "bg-primary text-on-primary" : "text-muted hover:text-ink"}`}
            >
              {name}
            </button>
          ))}
        </div>
      </Setting>
      <Setting name="Check for updates" onClick={() => tell("core", { do: "update", asked: true })} />
      {!version && <Setting name="Refresh covers" note="Only in development builds." onClick={() => tell("core", { do: "covers" })} />}
      <Setting name="Reset Codec" onClick={raise("reset")} />
    </>
  );
}

/** A row of Options: with a control on its right, or as a whole one button or switch. */
function Setting(props: { name: string; note?: string; disabled?: boolean; checked?: boolean; onClick?: (e: MouseEvent) => void; children?: ComponentChildren }) {
  const look = "flex min-h-11 w-full items-center justify-between gap-4 px-6 py-[6px] transition-[background-color,opacity] duration-150";
  const inside = (
    <>
      <div>
        <div class="leading-5 font-semibold">{props.name}</div>
        {props.note && <div class="text-[12px] leading-4 text-muted">{props.note}</div>}
      </div>
      {props.children}
    </>
  );
  if (!props.onClick) return <div data-row="" class={look}>{inside}</div>;
  return (
    <button
      data-row=""
      role={props.checked === undefined ? undefined : "switch"}
      aria-checked={props.checked}
      class={`${look} hover:bg-wash active:bg-wash-press disabled:opacity-40`}
      disabled={props.disabled}
      onClick={props.onClick}
    >
      {inside}
    </button>
  );
}

function Toggle(props: { name: string; note?: string; setting: "LaunchSteamSilent" | "ScanOnStartup" | "CloseToTray" }) {
  const on = useApp((s) => !!s.settings[props.setting]);
  return (
    <Setting name={props.name} note={props.note} checked={on} onClick={() => configure({ [props.setting]: !on } as Partial<Settings>)}>
      <span class={`switch flex-none ${on ? "on" : ""}`}>
        <span />
      </span>
    </Setting>
  );
}
