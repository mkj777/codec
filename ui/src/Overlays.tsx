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
      <Reveal open={!!menu} class="absolute" rise>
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
    <Reveal open={open} class="absolute inset-0 flex items-center justify-center bg-scrim">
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
export const SteamMark = ({ size }: { size: number }) => (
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
  const version = useApp((s) => s.version);
  const [tab, setTab] = useState<(typeof tabs)[number][0]>("library");
  const close = () => set({ panel: null });
  useEffect(() => {
    if (!open) return;
    return () => {
      if (useApp.getState().steam.waiting) tell("core", { do: "steam-cancel" });
    };
  }, [open]);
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
        <div class="min-h-0 flex-1 overflow-y-auto py-2">
          {tab === "library" && <LibraryTab />}
          {tab === "steam" && <SteamTab />}
          {tab === "app" && <AppTab />}
        </div>
        <footer class="flex justify-between px-6 pb-5 text-[12px] text-muted">
          <span>{version ? `Codec ${version}` : "Development build"}</span>
          <button class="transition-colors duration-150 hover:text-ink" onClick={() => openLink("https://github.com/mkj777/codec")}>GitHub</button>
        </footer>
      </div>
    </Reveal>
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
  const [leaving, setLeaving] = useState(false);
  useEffect(() => setLeaving(false), [connected]);
  return (
    <>
      {leaving ? (
        <div class="flex flex-col gap-1 px-6 py-[6px]">
          <span class="font-semibold">Disconnect Steam?</span>
          <span class="text-[12px] leading-4 text-muted">Steam-owned games will be hidden until you connect again.</span>
          <div class="mt-2 flex gap-2">
            <Button kind="primary" onClick={() => tell("core", { do: "steam-leave" })}>Disconnect</Button>
            <Button kind="text" onClick={() => setLeaving(false)}>Cancel</Button>
          </div>
        </div>
      ) : (
        <Setting name="Steam" note={connected ? `Connected as ${account}` : steam.waiting ? undefined : "Not connected"}>
          {connected ? (
            <div class="flex gap-2">
              <Button disabled={steam.busy} onClick={() => tell("core", { do: "steam" })}>{steam.busy ? "Syncing..." : "Sync now"}</Button>
              <Button kind="text" onClick={() => setLeaving(true)}>Disconnect</Button>
            </div>
          ) : (
            !steam.waiting && <Button onClick={connectSteam}>Connect</Button>
          )}
        </Setting>
      )}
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
  const [sure, setSure] = useState(false);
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
      {sure ? (
        <div class="flex flex-col gap-1 px-6 py-[6px]">
          <span class="font-semibold">Reset Codec?</span>
          <span class="text-[12px] leading-4 text-muted">Library, artwork, settings, logs, and Steam sign-in will be removed.</span>
          <div class="mt-2 flex gap-2">
            <Button
              kind="primary"
              onClick={() => {
                set({ resetting: true, panel: null, game: null });
                tell("reset");
              }}
            >
              Reset
            </Button>
            <Button kind="text" onClick={() => setSure(false)}>Cancel</Button>
          </div>
        </div>
      ) : (
        <Setting name="Reset Codec" onClick={() => setSure(true)} />
      )}
    </>
  );
}

/** A row of Options: with a control on its right, or as a whole one button. */
function Setting(props: { name: string; note?: string; disabled?: boolean; onClick?: () => void; children?: ComponentChildren }) {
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
  if (!props.onClick) return <div class={look}>{inside}</div>;
  return (
    <button class={`${look} hover:bg-wash active:bg-wash-press disabled:opacity-40`} disabled={props.disabled} onClick={props.onClick}>
      {inside}
    </button>
  );
}

function Toggle(props: { name: string; note?: string; setting: "LaunchSteamSilent" | "ScanOnStartup" | "CloseToTray" }) {
  const on = useApp((s) => !!s.settings[props.setting]);
  return (
    <Setting name={props.name} note={props.note}>
      <button
        role="switch"
        aria-label={props.name}
        aria-checked={on}
        class={`switch flex-none ${on ? "on" : ""}`}
        onClick={() => configure({ [props.setting]: !on } as Partial<Settings>)}
      >
        <span />
      </button>
    </Setting>
  );
}
