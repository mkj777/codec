import type { Game } from "./store";
import { date, size } from "./text";

const compare = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);
export const byName = (a: Game, b: Game) => compare(a.key, b.key) || compare(a.id, b.id);
export const favouritesFirst = (a: Game, b: Game) => +b.favourite - +a.favourite || byName(a, b);
const shortest = (a: Game, b: Game) => (a.length || Infinity) - (b.length || Infinity) || byName(a, b);

/** The launchers that install their games when Sundown asks: how the source of their games begins, and the id they have for one. */
const launchers: { key: string; name: string; source: RegExp; id: (g: Partial<Game>) => string | number | undefined }[] = [
  { key: "steam", name: "Steam", source: /^steam/i, id: (g) => g.steam },
  { key: "epic", name: "Epic Games", source: /^epic/i, id: (g) => g.epic },
  { key: "battlenet", name: "Battle.net", source: /^battle\.net$/i, id: (g) => g.battleNet },
];
const known = new Map<string, (typeof launchers)[number] | undefined>();
/** Asked for every game of the library at every change, so each source is only looked at once. */
export function launcherOf(source = "") {
  if (!known.has(source)) known.set(source, launchers.find((l) => l.source.test(source)));
  return known.get(source);
}

/** How the launcher of a game tells it apart. Empty for a game it does not install, such as one from elsewhere that carries its number on Steam. */
export function entry(g: Partial<Game>) {
  const launcher = launcherOf(g.source);
  const id = launcher?.id(g);
  return id ? entryOf({ launcher: launcher!.key, id: String(id) }) : "";
}
export const entryOf = (g: { launcher: string; id: string }) => `${g.launcher}:${g.id}`;
export const isOnItsWay = (g: Partial<Game>, installing: Set<string>) => installing.size > 0 && installing.has(entry(g));

/**
 * The games the library shows. What is not installed can be switched off for each launcher. On Steam, `steam`, it has to belong to the player or the family,
 * as soon as Sundown `knows` what does. What is only owned on Epic gives way to the same game from elsewhere.
 */
export function shown(games: Game[], installing: Set<string>, { steam = true, knows = false, epic = true }) {
  const onlyEpics = new Set<Game>();
  const ready = games.filter((g) => {
    if (g.hidden || !g.cover) return false;
    if (g.installed || isOnItsWay(g, installing)) return true;
    const launcher = launcherOf(g.source)?.key;
    if (launcher === "epic") {
      if (epic) onlyEpics.add(g);
      return epic;
    }
    return g.owned || g.family ? steam : !(knows && launcher === "steam");
  });
  if (!onlyEpics.size) return ready;
  const others = ready.filter((g) => !onlyEpics.has(g));
  const numbers = new Set(others.map((g) => g.steam).filter(Boolean));
  const names = new Set(others.map((g) => g.words));
  return ready.filter((g) => !onlyEpics.has(g) || (!numbers.has(g.steam) && !names.has(g.words)));
}

const PLACES = ["Steam", "Steam family", "Epic Games", "Battle.net", "Riot Games", "Added manually", "Folders on this PC"];
const placeOf = (g: Game) => (g.family ? "Steam family" : PLACES.includes(g.source) ? g.source : "Folders on this PC");

/** How many games came from where, and how many of them are on this PC. */
export function tally(games: Game[]) {
  const counts = new Map<string, { place: string; here: number; away: number }>();
  for (const game of games) {
    const place = placeOf(game);
    const count = counts.get(place) ?? { place, here: 0, away: 0 };
    count[game.installed ? "here" : "away"]++;
    counts.set(place, count);
  }
  return PLACES.flatMap((place) => counts.get(place) ?? []);
}

export const story = (game: Game) => (game.length ? `${Math.max(1, Math.round(game.length / 3600))} h` : "");

/** One way to look at the library that the search offers: which games, in which order, and what their covers say. */
export type Choice = { id: string; name: string; has: (g: Game) => boolean; order: (a: Game, b: Game) => number; says?: (g: Game) => string };

const TEN_HOURS = 10 * 3600;
export const choices: Choice[] = [
  { id: "all", name: "All games", has: () => true, order: favouritesFirst },
  { id: "away", name: "Not installed", has: (g) => !g.installed, order: favouritesFirst },
  { id: "short", name: "Under 10 hours", has: (g) => g.installed && g.length > 0 && g.length < TEN_HOURS, order: shortest, says: story },
  { id: "size", name: "Largest first", has: (g) => g.installed, order: (a, b) => b.size - a.size || byName(a, b), says: (g) => size(g.size) },
  { id: "added", name: "Newest first", has: (g) => g.installed, order: (a, b) => compare(b.added, a.added) || byName(a, b), says: (g) => date(g.added) },
];

const FROM = "from ";
export const from = (source: string): Choice => ({ id: FROM + source, name: source, has: (g) => g.source === source, order: favouritesFirst });
export const choice = (id: string | null) =>
  id === null ? undefined : id.startsWith(FROM) ? from(id.slice(FROM.length)) : choices.find((c) => c.id === id);

const months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
const DAY = 86_400_000;
const days = (from: Date, to: Date) =>
  Math.round((Date.UTC(to.getFullYear(), to.getMonth(), to.getDate()) - Date.UTC(from.getFullYear(), from.getMonth(), from.getDate())) / DAY);

/** The stretch of time a day belongs to: the last seven days, this month, a month by name, then whole years. */
export function span(played: string, now = new Date()) {
  const at = new Date(played);
  const past = days(at, now);
  if (past < 7) return "This week";
  const sameYear = at.getFullYear() === now.getFullYear();
  if (sameYear && at.getMonth() === now.getMonth()) return "This month";
  return sameYear || past < 120 ? months[at.getMonth()] : String(at.getFullYear());
}

export function ago(played: string, now = new Date()) {
  const past = days(new Date(played), now);
  if (past < 1) return "Today";
  if (past === 1) return "Yesterday";
  if (past < 14) return `${past} days ago`;
  if (past < 60) return `${Math.round(past / 7)} weeks ago`;
  if (past < 365) return `${Math.round(past / 30.4)} months ago`;
  const years = Math.round(past / 365);
  return years === 1 ? "A year ago" : `${years} years ago`;
}

const RECENT = 14 * DAY;
/** Installed lately and not played since. */
const isFresh = (g: Game, now: Date) =>
  g.installed && !!g.fetched && +now - Date.parse(g.fetched) < RECENT && !(g.played && Date.parse(g.played) > Date.parse(g.fetched));

/** The games of the side list: what is on this PC or on its way to it. Whoever asks for games that are not installed finds them there as well. */
export const listed = (games: Game[], installing: Set<string>, choice: string | null = null) =>
  choice === "all" || choice === "away" ? games : games.filter((g) => g.installed || isOnItsWay(g, installing));

/** Downloads first: what is on its way, then what has arrived and was not played since, latest first. Then every other game under the stretch of time it was last played in, latest first, and what was never played at the end, installed games before the others. */
export function history(all: Game[], now = new Date(), installing = new Set<string>()): (string | Game)[] {
  const isComing = (g: Game) => !g.installed && isOnItsWay(g, installing);
  const downloads = all.filter((g) => isComing(g) || isFresh(g, now));
  downloads.sort((a, b) => +isComing(b) - +isComing(a) || compare(b.fetched ?? "", a.fetched ?? "") || byName(a, b));
  const games = all.filter((g) => !downloads.includes(g));
  const order = (a: Game, b: Game) => compare(b.played ?? "", a.played ?? "") || (a.played ? 0 : +b.installed - +a.installed) || byName(a, b);
  let last = "";
  const played = games.sort(order).flatMap((game) => {
    const at = game.played ? span(game.played, now) : "Never played";
    if (at === last) return [game];
    last = at;
    return [at, game];
  });
  return downloads.length ? ["Downloads", ...downloads, ...played] : played;
}

/** Installed and never played, shortest first. Only Steam tells what was played without Sundown, so only its games can be called unplayed. */
export const unplayed = (games: Game[], begun: string[] = []) =>
  games.some((g) => g.played) ? games.filter((g) => g.installed && (!g.played || begun.includes(g.id)) && g.source === "Steam").sort(shortest) : [];
