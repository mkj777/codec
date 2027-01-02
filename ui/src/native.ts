import type { Game, Settings } from "./store";

declare global {
  /** Present when the interface runs in the native window, absent in a browser. */
  var native: { invoke(name: string, value?: unknown): string | undefined } | undefined;
  /** Called before a live reload; what it returns is `kept` in the next version of the interface. */
  var keep: (() => string) | undefined;
}

export type GameRecord = Record<string, unknown>;

/** A game on its way, by the id its launcher has for it: the bytes that are there so far, and which share is installed, from 0 to 1, and the bytes per second. */
export type Install = { launcher: string; id: string; done: number; total: number; share: number; speed: number };

export type Start = {
  games: GameRecord[];
  settings: Partial<Settings>;
  outcome: "loaded" | "missing" | "recovered" | "unreadable";
  administrator: boolean;
  steam: boolean;
  /** Missing in a development build. */
  version: string | null;
  /** Set for measurements and tests: no background work starts by itself. */
  quiet: boolean;
  /** Animations are switched off in Windows. */
  still: boolean;
  /** The games the launchers are installing now. */
  installing?: Install[];
  /** A reset has just emptied Sundown. */
  afterReset?: boolean;
};

/** What the native side and the core process report. */
export type Message =
  | { on: "game"; id: string; set: GameRecord }
  | { on: "gone"; id: string }
  | { on: "details"; id: string; loading: boolean }
  | { on: "settings"; set: Partial<Settings> }
  | {
      on: "import";
      active: boolean;
      scanning: boolean;
      background: boolean;
      queued: number;
      processing: number;
      added: number;
      skipped: number;
      failed: number;
      outcome: "None" | "Completed" | "Incomplete" | "Stopped" | "Cancelled";
      issues: { name: string; reason: string }[];
    }
  | { on: "add"; status: string }
  | { on: "covers"; done: number; total: number }
  | { on: "steam"; state: string; background: boolean; message?: string; done: number; total: number }
  | { on: "steam-code"; rows: string[] }
  | { on: "played"; id: string; state: "play" | "install" | "failed"; title?: string; detail?: string }
  | { on: "uninstall"; failed?: boolean; title: string; detail: string }
  | { on: "installing"; launcher: string; games: Install[] }
  | { on: "launch"; id: string; state: "play" | "install" | "broken" | "none" }
  | { on: "picked"; what: string; path: string | null; folder: string | null }
  | { on: "update"; status: "Checking" | "Downloading" | "Ready" | "NoUpdateFound" | "Error" | "DevelopmentMode"; percent: number; asked: boolean }
  | { on: "back" | "closing" | "idle" | "hidden" | "shown" | "quit" | "reset-done" | "reset-failed" | "no-folder" };

type Answers = {
  start: Start;
  game: GameRecord;
  open: boolean;
};

/** The games as stored, for the browser, where no native side answers. */
let stored: GameRecord[] = [];

export function ask<K extends keyof Answers>(name: K, value?: unknown): Answers[K] | undefined {
  if (!globalThis.native && name === "game") return { Launch: "play", ...stored.find((g) => g.Id === value) } as unknown as Answers[K];
  const answer = globalThis.native?.invoke(name, value);
  return answer === undefined ? undefined : JSON.parse(answer);
}

export const tell = (name: "patch" | "settings" | "core" | "pick" | "play" | "uninstall" | "folder" | "reset" | "start-over" | "quit", value?: unknown) =>
  void globalThis.native?.invoke(name, value);

export const kept = globalThis.native?.invoke("kept");

export function listen(receive: (message: Message) => void) {
  addEventListener("native", (event) => receive(event as unknown as Message));
}

export async function start(): Promise<Start> {
  if (globalThis.native) return ask("start")!;
  const games: GameRecord[] = (stored = await (await fetch("/library.json")).json());
  return { games, settings: { OnboardingCompleted: true, Theme: "Classic" }, outcome: "loaded", administrator: false, steam: true, version: null, quiet: true, still: false };
}

export const windowAction = (action: "minimize" | "maximize" | "close") => void globalThis.native?.invoke("window", action);

/** What the native picture decoder reports with a load event. */
export type PictureTones = { accent?: string; top?: number; corner?: number };

const plain = (text: string) => text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();

export const searchable = (text: string) => plain(text).replace(/[^\p{L}\p{N}]+/gu, " ").trim();

/** Turns what is stored about a game into what the shelf uses. Only what the record names is set. */
export function toGame(record: GameRecord): Partial<Game> {
  const game: Partial<Game> = {};
  if ("Name" in record) {
    game.name = String(record.Name ?? "");
    game.key = plain(game.name);
    game.words = searchable(game.name);
  }
  if ("Id" in record) game.id = String(record.Id);
  if ("ImportedFrom" in record) game.source = String(record.ImportedFrom ?? "");
  if ("SteamID" in record) game.steam = Number(record.SteamID) || 0;
  if ("EpicAppId" in record) game.epic = String(record.EpicAppId ?? "");
  if ("IsInstalled" in record) game.installed = !!record.IsInstalled;
  if ("IsSteamOwned" in record) game.owned = !!record.IsSteamOwned;
  if ("IsSteamFamily" in record) game.family = !!record.IsSteamFamily;
  if ("IsFavorite" in record) game.favourite = !!record.IsFavorite;
  if ("IsHidden" in record) game.hidden = !!record.IsHidden;
  if ("LibCapsuleCache" in record) game.cover = (record.LibCapsuleCache as string) || null;
  if ("LibIconCache" in record) game.icon = (record.LibIconCache as string) || null;
  if ("LastPlayedUtc" in record) game.played = (record.LastPlayedUtc as string) || null;
  if ("InstalledUtc" in record) game.fetched = (record.InstalledUtc as string) || null;
  if ("DateAdded" in record) game.added = String(record.DateAdded ?? "");
  if ("FolderSize" in record) game.size = Number(record.FolderSize) || 0;
  if ("TimeToCompleteMainStory" in record) game.length = Number(record.TimeToCompleteMainStory) || 0;
  if ("Executable" in record) game.program = String(record.Executable ?? "").toLowerCase();
  return game;
}
