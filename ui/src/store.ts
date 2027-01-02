import { useMemo } from "react";
import { create } from "zustand";
import { ask, type GameRecord, type Install, type Message, type Start, searchable, tell, toGame, windowAction } from "./native";
import { dismiss, dismissWork, notify, percent } from "./notice";
import { choice, entry, entryOf, favouritesFirst, shown } from "./shelf";
import { size } from "./text";

/** What the shelf and the rail know about every game. */
export type Game = {
  id: string;
  name: string;
  /** The name as it sorts. */
  key: string;
  /** The name as the search reads it. */
  words: string;
  source: string;
  /** Its number on Steam, 0 without one. */
  steam: number;
  /** The id at Epic, empty without one. */
  epic: string;
  /** The id at Battle.net, empty without one. */
  battleNet: string;
  installed: boolean;
  owned: boolean;
  /** Not the player's own on Steam, but of someone in the Steam family. */
  family: boolean;
  favourite: boolean;
  hidden: boolean;
  cover: string | null;
  icon: string | null;
  played: string | null;
  /** When it was last installed, if Sundown knew it before. */
  fetched: string | null;
  added: string;
  size: number;
  /** Seconds the main story takes; 0 when nobody knows. */
  length: number;
  program: string;
};

export type Settings = {
  OnboardingCompleted: boolean;
  ScanOnStartup: boolean;
  StartWithWindows: boolean;
  LaunchSteamSilent: boolean;
  /** Games that the player or the family owns on Steam and that are not installed stand in the library too. */
  ShowOwnedSteamGames: boolean;
  /** Games owned on Epic that are not installed stand in the library too. */
  ShowOwnedEpicGames: boolean;
  CloseToTray: boolean | null;
  SidebarWidth: number;
  Theme: "Codec" | "Classic" | null;
  /** The account whose games are shown, by the name it has on Steam. */
  SteamAccountName: string | null;
  /** Steam's files have named every game of an account. */
  KnowsSteamLibrary: boolean;
};

export type Panel = "search" | "options" | null;
export type Overlay = "settings" | "media" | "franchise" | null;
/** What Sundown asks before it goes on. Without `refuse` the second answer only takes the question back. */
export type Question = {
  title: string;
  text: string;
  yes: string;
  no?: string;
  danger?: boolean;
  answer: () => void;
  refuse?: () => void;
};
/** What the page of a game shows: everything stored about it, and what its play button does. */
export type Detail = GameRecord & { Id: string; Name: string; Launch?: "play" | "install" | "broken" | "none"; /** The launcher that can uninstall it. */ Uninstalls?: string | null };

type State = {
  games: Game[];
  settings: Partial<Settings>;
  ready: boolean;
  quiet: boolean;
  still: boolean;
  unreadable: boolean;
  version: string | null;
  /** The window is closed to the tray: nothing is drawn, so nothing is kept. */
  hidden: boolean;
  query: string;
  /** What was picked in the search, by the id of the choice. */
  choice: string | null;
  /** Games played for the first time since Sundown opened. They keep their place, so no other game slides under the pointer. */
  begun: string[];
  game: string | null;
  /** Counts the changes to stored games, so an open page reads its game again. */
  revision: number;
  panel: Panel;
  overlay: Overlay;
  menu: { game: string; x: number; y: number } | null;
  question: Question | null;
  importing: { active: boolean; scanning: boolean; added: number; left: number; outcome: string };
  /** Games on the shelf whose details and art are still on their way. */
  loading: string[];
  /** What the play button of a game does, once its drive has answered. */
  launches: Record<string, NonNullable<Detail["Launch"]>>;
  /** The games the launchers are installing now. */
  installing: Install[];
  /** The game that would not start just now. */
  failed: string | null;
  welcome: "hello" | "scanning" | "done" | null;
  resetting: boolean;
  /** The reset has deleted everything. */
  erased: boolean;
  /** This interface was built right after a reset. */
  arrived: boolean;
};

const fresh: Omit<Game, "id" | "name" | "key" | "words"> = {
  source: "", steam: 0, epic: "", battleNet: "", installed: false, owned: false, family: false, favourite: false, hidden: false,
  cover: null, icon: null, played: null, fetched: null, added: "", size: 0, length: 0, program: "",
};

export const useApp = create<State>()(() => ({
  games: [],
  settings: {},
  ready: false,
  quiet: false,
  still: false,
  unreadable: false,
  version: null,
  hidden: false,
  query: "",
  choice: null,
  begun: [],
  game: null,
  revision: 0,
  panel: null,
  overlay: null,
  menu: null,
  question: null,
  importing: { active: false, scanning: false, added: 0, left: 0, outcome: "None" },
  loading: [],
  launches: {},
  installing: [],
  failed: null,
  welcome: null,
  resetting: false,
  erased: false,
  arrived: false,
}));

export const set = useApp.setState;
const now = useApp.getState;

/** A dialog covers everything else, so the keyboard stays inside it. */
export const isModal = (s: State) => s.panel === "options" || s.question !== null || s.resetting || s.welcome !== null;

export function begin(start: Start) {
  document.documentElement.toggleAttribute("data-still", start.still);
  const games = start.games.map((record) => ({ name: "", key: "", words: "", ...fresh, ...toGame(record) }) as Game);
  const unreadable = start.outcome === "unreadable";
  const welcome = !games.length && !start.settings.OnboardingCompleted && !unreadable;
  if (welcome && !start.quiet) tell("core", { do: "prepare" });
  set({
    games,
    settings: { ShowOwnedSteamGames: true, ShowOwnedEpicGames: true, ...start.settings },
    unreadable,
    quiet: start.quiet,
    still: start.still,
    version: start.version,
    ready: true,
    welcome: welcome ? "hello" : null,
    arrived: !!start.afterReset,
    installing: start.installing ?? [],
  });
  // Games on the shelf mean the first start is over, even when it was cut off before its last click.
  if (games.length && !start.settings.OnboardingCompleted && !unreadable) configure({ LaunchSteamSilent: start.settings.LaunchSteamSilent ?? true, OnboardingCompleted: true, ScanOnStartup: true });
  if (start.administrator)
    notify({ id: "admin", kind: "warning", text: "Running as Administrator", detail: "Some features may not work correctly.", closes: true });
  if (unreadable)
    notify({ id: "library", kind: "error", text: "Library could not be read", detail: "Nothing was deleted. Restart Sundown to try again.", closes: true });
  if (start.outcome === "recovered") notify({ id: "library", kind: "info", text: "Library restored from backup", closes: true });
  setInterval(() => !now().hidden && !now().quiet && tell("core", { do: "achievements" }), HALF_AN_HOUR);
}

const HALF_AN_HOUR = 30 * 60_000;
let maintained = 0;

/** Work that waits until the shelf is on screen. It is done again when Sundown comes back from the tray after a while. */
export function maintain() {
  const { quiet, settings, unreadable, welcome } = now();
  if (quiet || welcome || Date.now() - maintained < HALF_AN_HOUR) return;
  maintained = Date.now();
  tell("core", { do: "maintain", scan: !!settings.OnboardingCompleted && !!settings.ScanOnStartup && !unreadable });
}

export function configure(change: Partial<Settings>) {
  tell("settings", change);
  set((s) => ({ settings: { ...s.settings, ...change } }));
}

export function patch(id: string, change: GameRecord) {
  tell("patch", { id, set: change });
  merge(id, change);
}

const merge = (id: string, change: GameRecord) => mergeAll([{ id, set: change }]);

/** Where each game stands in the list that `of` names. A change leaves every game at its place. */
let index: { of: Game[]; places: Map<string, number> } = { of: [], places: new Map() };

function mergeAll(changes: { id: string; set: GameRecord }[]) {
  set((s) => {
    if (index.of !== s.games) index = { of: s.games, places: new Map(s.games.map((g, i) => [g.id, i])) };
    const { places } = index;
    const games = [...s.games];
    let [known, differs] = [false, false];
    for (const { id, set: change } of changes) {
      const at = places.get(id);
      // Only a whole record brings a game; this one is gone.
      if (at === undefined && !("Id" in change)) continue;
      known = true;
      const update = toGame(change);
      if (at === undefined) {
        places.set(id, games.length);
        games.push({ name: "", key: "", words: "", ...fresh, ...update, id });
      } else if (Object.keys(update).length) games[at] = { ...games[at], ...update };
      else continue;
      differs = true;
    }
    if (differs) index.of = games;
    return known ? { revision: s.revision + 1, ...(differs && { games }) } : {};
  });
}

export function toggleFavourite(game: Game) {
  patch(game.id, { IsFavorite: !game.favourite });
  set({ menu: null });
}

export function hide(id: string) {
  patch(id, { IsHidden: true });
  set({ game: null, overlay: null });
}

export function restore(game: Game) {
  patch(game.id, { IsHidden: false });
  notify({ id: "action", kind: "done", text: "Game restored", detail: game.name, ownDetail: true, hides: true });
}

// What the player asks for shows at once. `settle` takes it back when the work process ends without having begun.
export const scan = () => {
  reached = 0;
  notify({ id: "scan", kind: "working", text: "Looking for games" });
  set((s) => ({ importing: { ...s.importing, active: true, scanning: true, added: 0, left: 0 } }));
  tell("core", { do: "scan" });
};
function add(path: string) {
  const { games } = now();
  const same = games.filter((g) => g.program === path.toLowerCase());
  if (same.length && same.every((g) => g.hidden)) restore(same[0]);
  else tell("core", { do: "add", path });
}

const addProblems: Record<string, Parameters<typeof notify>[0]> = {
  Missing: { id: "add", kind: "error", text: "That file no longer exists", detail: "Pick it again from its folder.", hides: true },
  Invalid: { id: "add", kind: "error", text: "That file is not a game", detail: "Choose the game's own .exe, not an installer.", hides: true },
  Duplicate: { id: "add", kind: "done", text: "Already in your library", hides: true },
};

let reached = 0;
const SETTLES = 4000;
/** The games the player asked to uninstall. */
const leaving = new Set<string>();

/** How long messages about games are collected. A search brings thousands, and each look at the whole library takes a while. */
const COLLECTS = 100;
/** In a large library they are collected for longer, so that looking at it only takes this share of the time. */
const SHARE = 0.03;
let collects = COLLECTS;
type Bulk = Extract<Message, { on: "game" | "details" | "import" }>;
let collected: Bulk[] = [];

/** Takes a message from the native side. Those that come in crowds are worked off together, any other at once and in its turn. */
export function collect(message: Message) {
  if (message.on === "game" || message.on === "details" || message.on === "import") {
    if (!collected.length) setTimeout(workOff, collects);
    collected.push(message);
  } else {
    workOff();
    receive(message);
  }
}

function workOff() {
  const messages = collected;
  if (!messages.length) return;
  collected = [];
  const begun = performance.now();
  // Runs after the library has been drawn anew.
  setTimeout(() => (collects = Math.min(2000, Math.max(COLLECTS, (performance.now() - begun) / SHARE))), 0);
  const of = <K extends Bulk["on"]>(on: K) => messages.filter((m): m is Extract<Bulk, { on: K }> => m.on === on);
  takeGames(of("game"));
  const details = of("details");
  if (details.length) {
    const last = new Map(details.map((m) => [m.id, m.loading]));
    set((s) => ({ loading: [...s.loading.filter((id) => !last.has(id)), ...[...last].filter(([, loading]) => loading).map(([id]) => id)] }));
  }
  // How far a search is only counts in its newest message, but its begin and its end always do.
  const imports = of("import");
  imports.filter((m, i) => m.active !== imports[i + 1]?.active).forEach(showImport);
}

function takeGames(changes: { id: string; set: GameRecord }[]) {
  if (!changes.length) return;
  const gone = new Set(changes.filter((c) => c.set.IsInstalled === false).map((c) => c.id));
  const before = gone.size ? now().games.filter((g) => g.installed && gone.has(g.id)) : [];
  mergeAll(changes);
  before.forEach(showUninstalled);
}

export function receive(message: Message) {
  switch (message.on) {
    case "game":
      takeGames([message]);
      break;
    case "installing": {
      const { installing } = now();
      // Each launcher only speaks for its own games.
      const others = installing.filter((old) => old.launcher !== message.launcher);
      const ended = installing.filter((old) => old.launcher === message.launcher && !message.games.some((g) => g.id === old.id));
      set({ installing: [...others, ...ended, ...message.games] });
      // The core says a moment later that a finished game is installed. Until then it is not offered for installing.
      if (ended.length) setTimeout(() => set({ installing: now().installing.filter((g) => !ended.includes(g)) }), SETTLES);
      break;
    }
    case "gone":
      set((s) => ({
        games: s.games.filter((g) => g.id !== message.id),
        ...(s.game === message.id && { game: null, overlay: null }),
        ...(s.menu?.game === message.id && { menu: null }),
      }));
      break;
    case "details":
      set((s) => ({ loading: [...s.loading.filter((id) => id !== message.id), ...(message.loading ? [message.id] : [])] }));
      break;
    case "settings":
      set((s) => ({ settings: { ...s.settings, ...message.set } }));
      break;
    case "import":
      showImport(message);
      break;
    case "add":
      notify(addProblems[message.status] ?? { id: "add", kind: "error", text: "Could not add that game", detail: "Try again in a moment.", hides: true });
      break;
    case "covers":
      if (message.done < message.total) {
        const share = (message.done / message.total) * 100;
        notify({ id: "covers", kind: "working", text: percent("Updating covers", share), percent: share });
      } else dismiss("covers");
      break;
    case "played":
      showPlayed(message);
      break;
    case "uninstall":
      if (message.failed) notify({ id: "action", kind: "error", text: message.title, ownText: true, detail: message.detail, closes: true });
      else notify({ id: "action", kind: "info", text: message.title, detail: message.detail, ownDetail: true, hides: true });
      break;
    case "launch":
      set((s) => ({ launches: { ...s.launches, [message.id]: message.state } }));
      break;
    case "no-folder":
      notify({ id: "action", kind: "error", text: "Couldn't open the folder", detail: "It may have moved. Choose the game's new file under Change.", closes: true });
      break;
    case "picked":
      if (!message.path) break;
      if (message.what === "game") add(message.path);
      else chooseLaunch(message.what, message.path, message.folder);
      break;
    case "update":
      showUpdate(message);
      break;
    case "hidden":
    case "shown":
      set({ hidden: message.on === "hidden", overlay: null, menu: null, panel: null });
      if (message.on === "shown") maintain();
      break;
    case "quit":
      tell("quit");
      break;
    case "back":
      if (!now().welcome) back();
      break;
    case "closing":
      set({ question: closing });
      break;
    case "reset-done":
      set({ erased: true });
      break;
    case "reset-failed":
      set({ resetting: false });
      notify({ id: "reset", kind: "error", text: "Sundown could not be reset", detail: "Another program may be using its files. Close it, then try again.", closes: true });
      break;
    case "idle":
      settle();
  }
}

const closing: Question = {
  title: "Keep Sundown open?",
  text: "Sundown can stay in the tray when you close the window, so it opens at once the next time.",
  yes: "Keep open",
  no: "Close",
  answer: () => closeWith(true),
  refuse: () => closeWith(false),
};

function closeWith(tray: boolean) {
  configure({ CloseToTray: tray });
  windowAction("close");
}

/** The core program has ended. After a crash its last messages are missing, so nothing may stay busy. */
function settle() {
  const { importing } = now();
  set({ loading: [] });
  if (importing.active) {
    showImport({
      on: "import", active: false, scanning: false, background: false, outcome: "Stopped",
      added: importing.added, skipped: 0, failed: 0, queued: 0, processing: 0, issues: [],
    });
  }
  dismissWork();
}

function showImport(state: Extract<Message, { on: "import" }>) {
  const left = state.queued + state.processing;
  const was = now().importing.active;
  set({ importing: { active: state.active, scanning: state.scanning, added: state.added, left, outcome: state.outcome } });
  if (state.active) {
    if (!was) {
      reached = 0;
      // What an earlier search ended with is no longer true. A shown search takes over its card instead.
      if (state.background) dismiss("scan");
    }
    const done = state.added + state.skipped + state.failed;
    const total = done + left;
    reached = total ? Math.max(reached, Math.min(99, (done / total) * 100)) : reached;
    const text = total ? percent("Adding games", reached) : state.scanning ? "Looking for games" : "Adding games";
    if (!state.background) notify({ id: "scan", kind: "working", text, percent: total ? reached : null, added: state.added, left });
    return;
  }
  if (!was || state.outcome === "Cancelled") return dismissWork("scan");
  if (state.outcome === "Stopped") {
    notify({ id: "scan", kind: "error", text: "The scan failed", detail: "Scan again. Games already found were kept.", closes: true });
    return;
  }
  // No scan ran: a game was added by hand, and when it was not, the answer to that already says why.
  if (state.outcome === "None") {
    if (state.added) notify({ id: "scan", kind: "done", text: state.added === 1 ? "Game added" : `${state.added} games added`, hides: true });
    else dismissWork("scan");
    return;
  }
  if (state.background && !state.added) return dismissWork("scan");
  const count = state.issues.length;
  if (state.outcome === "Incomplete" && count && !state.background) {
    const items = [...new Map(state.issues.map((i) => [i.name, i])).values()].sort((a, b) => (a.name < b.name ? -1 : 1));
    const detail = count === 1 ? "1 game could not be added" : `${count} games could not be added`;
    notify({ id: "scan", kind: "warning", text: "Scan finished with gaps", detail, items, closes: true });
    return;
  }
  const detail = !state.added ? "No new games found" : state.added === 1 ? "1 game added" : `${state.added} games added`;
  notify({ id: "scan", kind: "done", text: "Scan complete", detail, hides: true });
}

function showUpdate({ status, percent: done, asked }: Extract<Message, { on: "update" }>) {
  const id = "update";
  if (status === "Downloading") notify({ id, kind: "download", text: percent("Downloading update", done), percent: done });
  else if (status === "Ready") {
    notify({ id, kind: "update", text: "Update ready", closes: true, action: { text: "Restart", run: () => tell("core", { do: "restart" }) } });
  } else if (!asked) dismiss(id);
  else if (status === "Checking") notify({ id, kind: "working", text: "Checking for updates" });
  else if (status === "NoUpdateFound") notify({ id, kind: "done", text: "Sundown is up to date", hides: true });
  else if (status === "DevelopmentMode") notify({ id, kind: "info", text: "Dev mode", hides: true });
  else notify({ id, kind: "error", text: "Update failed", detail: "Check your connection, then check again in Options.", closes: true });
}

function chooseLaunch(what: string, path: string, folder: string | null) {
  const { game } = now();
  if (!game) return;
  const source = now().games.find((g) => g.id === game)?.source ?? "";
  // Riot's own way to start is a shortcut that no later scan brings back, so it is kept for Reset.
  const record = /^riot/i.test(source) ? ask("game", game) : undefined;
  const imported = record?.ImportedLaunchScript ?? (record?.UseLaunchScriptOverride ? null : record?.LaunchScript) ?? null;
  const kept = record ? { ImportedLaunchScript: imported } : {};
  if (what === "script") {
    patch(game, { ...kept, LaunchScript: path, UseLaunchScriptOverride: true, UseExecutableOverride: false });
    return;
  }
  const launcher = /^(steam|epic|battle\.net|riot)/i.test(source);
  patch(game, { ...kept, Executable: path, FolderLocation: folder, LaunchScript: imported, UseLaunchScriptOverride: false, UseExecutableOverride: launcher });
}

/** What the play button of a game does. Until the drive has answered, which takes a while when it sleeps, an installed game counts as ready to play. */
export function useLaunch(game?: Detail) {
  const known = useApp((s) => (game ? s.launches[game.Id] : undefined));
  const at = game && !game.IsInstalled ? entry(toGame(game)) : "";
  const installing = useApp((s) => at !== "" && s.installing.some((g) => entryOf(g) === at));
  return installing ? "installing" : (known ?? game?.Launch ?? (game?.IsInstalled ? "play" : undefined));
}

/** How far the launcher is with a game, by its `entry`, once something of it is there. */
export const useProgress = (at: string) =>
  useApp((s) => s.installing.find((g) => entryOf(g) === at && g.done > 0));
/** The share that is installed, or how much is there while nobody knows the whole. */
export const share = (install: Install) => (install.total ? `${Math.floor(install.share * 100)}%` : size(install.done));

/** Starts a game. How it went arrives later, as a `played` message. */
export function play(id: string) {
  set({ failed: null });
  if (globalThis.native) tell("play", id);
  else receive({ on: "played", id, state: "play" });
}

/** Its launcher asks the player and takes the game from the disk. Sundown notices by itself when it is gone. */
export function uninstall(id: string) {
  leaving.add(id);
  tell("uninstall", id);
}

/** Says that a game is gone when the player waits for it. A page whose game leaves the library with it closes. */
function showUninstalled({ id, name }: Game) {
  const isOpen = now().game === id;
  if (!leaving.delete(id) && !isOpen) return;
  notify({ id: "action", kind: "done", text: "Uninstalled", detail: name, ownDetail: true, hides: true });
  const left = now().games.filter((g) => g.id === id);
  if (isOpen && !shown(left, new Set(), filter(now())).length) set({ game: null, overlay: null });
}

function showPlayed({ id, state, title, detail }: Extract<Message, { on: "played" }>) {
  if (state === "failed") {
    set({ failed: id });
    notify({ id: "action", kind: "error", text: title ?? "", ownText: true, detail, closes: true });
  }
  if (state === "play") {
    if (now().games.some((g) => g.id === id && !g.played)) set((s) => ({ begun: [...s.begun, id] }));
    patch(id, { LastPlayedUtc: new Date().toISOString() });
  }
}

/** Steps back by one layer; false when there is nothing to step back from. */
export function back() {
  const { menu, question, overlay, panel, game, query, choice } = now();
  if (menu) set({ menu: null });
  else if (question) set({ question: null });
  else if (panel) set({ panel: null });
  else if (overlay) set({ overlay: null });
  else if (game) set({ game: null });
  else if (query || choice) set({ query: "", choice: null });
}

/** The games on their way, by their `entry`. It stays the same while they only get further. */
export function useInstalling() {
  const entries = useApp((s) => s.installing.map(entryOf).join("\n"));
  return useMemo(() => new Set(entries ? entries.split("\n") : []), [entries]);
}

/** What the settings let `shown` show. Without an account nobody can say whose Steam games those are. */
const filter = ({ settings: { ShowOwnedSteamGames, SteamAccountName, KnowsSteamLibrary, ShowOwnedEpicGames } }: Pick<State, "settings">) =>
  ({ steam: !!ShowOwnedSteamGames && !!SteamAccountName, knows: KnowsSteamLibrary, epic: ShowOwnedEpicGames });

const none: Game[] = [];

/** What the library shows. Behind the greeting of a first start it rests, which leaves the time to the animation. */
export function useReady(): Game[] {
  const resting = useApp((s) => s.welcome !== null);
  const found = useFound(!resting);
  return resting ? none : found;
}

export function useFound(wanted = true): Game[] {
  const games = useApp((s) => (wanted ? s.games : none));
  const installing = useInstalling();
  const settings = useApp((s) => s.settings);
  return useMemo(() => shown(games, installing, filter({ settings })), [games, settings, installing]);
}

/** What was asked for by typing or by a choice in the search; nothing while neither was used. */
export function useAnswer(): { name: string; games: Game[]; says?: (g: Game) => string } | null {
  const ready = useReady();
  const query = useApp((s) => s.query);
  const chosen = useApp((s) => s.choice);
  return useMemo(() => {
    const words = searchable(query);
    if (words) {
      const tokens = words.split(" ");
      const rank = (g: Game) => (g.words.startsWith(words) ? 0 : tokens.every((token) => g.words.includes(token)) ? 1 : 2);
      const games = ready.filter((g) => tokens.every((token) => matches(g.words, token)));
      return { name: "Results", games: games.sort((a, b) => rank(a) - rank(b) || favouritesFirst(a, b)) };
    }
    const asked = choice(chosen);
    return asked ? { name: asked.name, games: ready.filter(asked.has).sort(asked.order), says: asked.says } : null;
  }, [ready, query, chosen]);
}

export function matches(words: string, token: string) {
  if (words.includes(token)) return true;
  const allowed = token.length <= 3 ? 0 : token.length <= 6 ? 1 : 2;
  if (!allowed) return false;
  return words.split(" ").some((word) => {
    if (distance(token, word) <= allowed) return true;
    return word.length > token.length && distance(token, word.slice(0, token.length)) <= allowed;
  });
}

/** How many slips of the keys lie between two words; swapped neighbours count as one. */
function distance(a: string, b: string) {
  if (Math.abs(a.length - b.length) > 2) return 3;
  let [older, before] = [[] as number[], Array.from({ length: b.length + 1 }, (_, i) => i)];
  for (let i = 1; i <= a.length; i++) {
    const row = [i];
    for (let j = 1; j <= b.length; j++) {
      row[j] = Math.min(before[j] + 1, row[j - 1] + 1, before[j - 1] + +(a[i - 1] !== b[j - 1]));
      if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1]) row[j] = Math.min(row[j], older[j - 2] + 1);
    }
    [older, before] = [before, row];
  }
  return before[b.length];
}
