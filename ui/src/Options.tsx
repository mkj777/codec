import { ChevronDown, Library, SlidersHorizontal } from "lucide-preact";
import { useEffect, useMemo, useState } from "react";
import { SteamCode } from "./Code";
import { GitHubMark, SteamMark } from "./marks";
import { tell } from "./native";
import { Button, openLink, Reveal } from "./parts";
import { Group, Heading, Row, Switch, Verb } from "./popup";
import { configure, connectSteam, isConnected, restore, scan, type Settings, set, syncSteam, useApp, useReady } from "./store";

const pages = [
  { name: "Library", icon: Library, page: LibraryPage },
  { name: "Steam", icon: SteamMark, page: SteamPage },
  { name: "App", icon: SlidersHorizontal, page: AppPage },
];

export function Options() {
  const open = useApp((s) => s.panel === "options");
  useEffect(() => {
    if (!open) return;
    return () => {
      if (useApp.getState().steam.waiting) tell("core", { do: "steam-cancel" });
    };
  }, [open]);
  return (
    <Reveal open={open} layer class="absolute inset-0 flex items-center justify-center bg-scrim">
      <Surface />
    </Reveal>
  );
}

/** Built like the app itself: a rail that names the pages, and the page beside it. */
function Surface() {
  const asked = useApp((s) => s.question !== null);
  const [at, setAt] = useState(0);
  const { name, page: Page } = pages[at];
  const close = () => set({ panel: null });
  return (
    <>
      <div class="absolute inset-0" onClick={close} />
      <div inert={asked} class="popup relative flex h-[528px] max-h-[calc(100%-64px)] w-[680px] overflow-hidden rounded-large">
        <div class="flex w-[184px] flex-none flex-col border-r border-line bg-surface px-3 pb-3">
          <h2 class="flex h-14 flex-none items-center px-3 text-[18px] leading-6 font-bold tracking-[-0.27px]">Options</h2>
          <nav role="tablist" class="flex flex-1 flex-col gap-1">
            {pages.map(({ name, icon: Icon }, i) => (
              <button
                key={name}
                role="tab"
                aria-selected={i === at}
                data-first={i === at || undefined}
                onClick={() => setAt(i)}
                class={`side ${i === at ? "on bg-row-selected font-semibold text-ink" : "text-ink-quiet hover:bg-row-hover hover:text-ink"}`}
              >
                <span class="row-marker absolute top-[9px] left-0 h-[14px] w-[3px] rounded-full bg-primary" />
                <Icon size={16} strokeWidth={1.75} />
                {name}
              </button>
            ))}
          </nav>
          <button class="side text-muted hover:bg-row-hover hover:text-ink" onClick={() => openLink("https://github.com/mkj777/sundown")}>
            <GitHubMark size={16} />
            GitHub
          </button>
        </div>
        <section class="flex min-w-0 flex-1 flex-col">
          <Heading name={name} label="Close options" onClose={close} />
          <div key={name} class="min-h-0 flex-1 overflow-y-auto px-3 pb-1">
            <Page />
          </div>
        </section>
      </div>
    </>
  );
}

function LibraryPage() {
  const busy = useApp((s) => s.importing.active);
  const games = useApp((s) => s.games);
  const hasEpic = games.some((g) => g.epic);
  const [open, setOpen] = useState(false);
  const hidden = useMemo(() => games.filter((g) => g.hidden).sort((a, b) => (a.key < b.key ? -1 : 1)), [games]);
  return (
    <>
      <Group>
        <Row name="Find games" note="Search this PC for installed games." disabled={busy} onClick={scan}>
          <Verb>{busy ? "Scanning" : "Scan"}</Verb>
        </Row>
        <Row name="Add a game" note="Choose its .exe file yourself." disabled={busy} onClick={() => tell("pick", { what: "game" })}>
          <Verb>Browse</Verb>
        </Row>
        {hasEpic && <Toggle name="Owned Epic games" note="Show games you own on Epic that are not installed." setting="ShowOwnedEpicGames" />}
      </Group>
      {hidden.length > 0 && (
        <Group>
          <Row name="Hidden games" note={hidden.length === 1 ? "1 game, ignored by scans" : `${hidden.length} games, ignored by scans`} open={open} onClick={() => setOpen(!open)}>
            <ChevronDown size={16} strokeWidth={1.75} class={`mr-2 text-ink-quiet transition-transform duration-150 ${open ? "rotate-180" : ""}`} />
          </Row>
          {open && hidden.map((game) => (
            <div key={game.id} class="flex h-10 items-center gap-6 px-3">
              <span data-own class="min-w-0 flex-1 truncate text-ink-soft">{game.name}</span>
              <Button onClick={() => restore(game)}>Restore</Button>
            </div>
          ))}
        </Group>
      )}
    </>
  );
}

const disconnect = {
  title: "Disconnect Steam?",
  text: "Games you own on Steam leave your library until you connect again.",
  yes: "Disconnect",
  answer: () => tell("core", { do: "steam-leave" }),
};

function SteamPage() {
  const steam = useApp((s) => s.steam);
  const connected = useApp(isConnected);
  const account = useApp((s) => s.settings.SteamAccountName);
  return (
    <>
      <Group>
        {connected ? (
          <>
            <Row name="Steam account" note={`Connected as ${account}`}>
              <div class="flex gap-2">
                <Button disabled={steam.busy} onClick={syncSteam}>{steam.busy ? "Syncing" : "Sync now"}</Button>
                <Button onClick={() => set({ question: disconnect })}>Disconnect</Button>
              </div>
            </Row>
          </>
        ) : (
          <Row name="Steam account" note={steam.waiting ? "Waiting for your phone" : "Adds the games you own and your achievements. Not needed to start Steam games."}>
            {steam.waiting ? (
              <Button onClick={() => tell("core", { do: "steam-cancel" })}>Cancel</Button>
            ) : (
              <Button onClick={connectSteam}>
                <SteamMark size={14} />
                Connect
              </Button>
            )}
          </Row>
        )}
        {steam.waiting && (
          <div class="flex items-center gap-6 px-3 pt-2 pb-3">
            <SteamCode side={168} />
            <p class="flex-1 text-[14px] leading-[22px] text-ink-soft">
              Open the Steam app on your phone, tap Steam Guard and scan this code.
            </p>
          </div>
        )}
        <Toggle name="Games not installed" note="Show what you and your Steam family own but have not installed." setting="ShowOwnedSteamGames" />
        <Toggle name="Launch Steam quietly" note="Start Steam without its window." setting="LaunchSteamSilent" />
      </Group>
    </>
  );
}

const reset = {
  title: "Reset Sundown?",
  text: "This deletes your library, artwork, settings, logs and Steam sign-in from this PC. Your games stay installed.",
  yes: "Reset",
  danger: true,
  answer: () => {
    set({ resetting: true, panel: null, game: null });
    tell("reset");
  },
};

function AppPage() {
  const version = useApp((s) => s.version);
  return (
    <>
      <Group>
        <Toggle name="Scan on startup" note="Look for new games when Sundown opens." setting="ScanOnStartup" />
        <Toggle name="Close to tray" note="Keep running when the window closes." setting="CloseToTray" />
        <Toggle name="Start with Windows" note="Wait in the tray, without a window." setting="StartWithWindows" />
      </Group>
      <Group>
        <Row name="Design">
          <Designs />
        </Row>
      </Group>
      <Group>
        <Row name="Updates" note={version ? `Sundown ${version}` : "Development build"} onClick={() => tell("core", { do: "update", asked: true })}>
          <Verb>Check</Verb>
        </Row>
        {!version && (
          <Row name="Covers" note="Only in development builds." onClick={() => tell("core", { do: "covers" })}>
            <Verb>Refresh</Verb>
          </Row>
        )}
        <Row name="Start over" note="Delete everything Sundown has stored." onClick={() => set({ question: reset })}>
          <Verb danger>Reset</Verb>
        </Row>
      </Group>
    </>
  );
}

/** The names settings.json knows, and what the player reads. */
const designs = { Classic: "Classic", Codec: "Warm" } as const;

/** Each design as the player's own shelf in small: `data-design` gives the picture the colours it stands for. */
function Designs() {
  const theme = useApp((s) => s.settings.Theme ?? "Classic");
  const covers = useReady().slice(0, 3);
  return (
    <div role="radiogroup" class="flex gap-4 py-1">
      {(Object.keys(designs) as (keyof typeof designs)[]).map((name) => (
        <button
          key={name}
          role="radio"
          aria-checked={theme === name}
          onClick={() => configure({ Theme: name })}
          class={`design flex flex-col items-center gap-[6px] text-[12.5px] leading-[18px] font-semibold ${theme === name ? "on text-ink" : "text-muted"}`}
        >
          <span data-design={name.toLowerCase()} class="flex h-[72px] w-[116px] overflow-hidden rounded-small bg-canvas">
            <span class="flex w-6 flex-none flex-col gap-[5px] bg-rail px-1 pt-2">
              <span class="h-[3px] w-4 rounded-full bg-primary" />
              <span class="h-[3px] w-3 rounded-full bg-line-strong" />
              <span class="h-[3px] w-4 rounded-full bg-line-strong" />
              <span class="h-[3px] w-3 rounded-full bg-line-strong" />
            </span>
            <span class="relative flex-1">
              {[0, 1, 2].map((i) => (
                <span key={i} class="absolute top-2 h-9 w-6 overflow-hidden rounded-[2px] bg-raised" style={{ left: 8 + i * 28 }}>
                  {covers[i]?.cover && <img src={covers[i].cover} class="h-full w-full object-cover" />}
                </span>
              ))}
              <span class="absolute bottom-2 left-2 h-[9px] w-7 rounded-full bg-primary" />
            </span>
          </span>
          {designs[name]}
        </button>
      ))}
    </div>
  );
}

function Toggle(props: { name: string; note?: string; setting: "LaunchSteamSilent" | "ScanOnStartup" | "StartWithWindows" | "CloseToTray" | "ShowOwnedSteamGames" | "ShowOwnedEpicGames" }) {
  const on = useApp((s) => !!s.settings[props.setting]);
  return (
    <Row name={props.name} note={props.note} checked={on} onClick={() => configure({ [props.setting]: !on } as Partial<Settings>)}>
      <Switch on={on} />
    </Row>
  );
}
