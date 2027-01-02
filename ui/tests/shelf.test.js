import assert from "node:assert/strict";
import { registerHooks } from "node:module";
import { test } from "node:test";

registerHooks({ resolve: (name, context, next) => next(name.startsWith("./") && !name.endsWith(".ts") ? `${name}.ts` : name, context) });
const { ago, choice, entry, history, listed, shown, span, tally, unplayed } = await import("../src/shelf.ts");

const now = new Date(2026, 11, 27, 9);
const before = (days) => new Date(2026, 11, 27 - days, 23, 30).toISOString();
const game = (id, more) => ({ id, key: id, source: "Steam", installed: true, favourite: false, played: null, added: "", size: 0, length: 0, ...more });
const ids = (games) => games.map((g) => g.id ?? g);

test("US-004: the first start tells where the games came from and how many are on this PC", () => {
  const from = (source, installed, family) => game(source, { source, installed, family });
  const games = [from("Heuristic Scan", true), from("Riot Games", true), from("Steam", true), from("Steam", false), from("Steam", false), from("Steam", false, true)];
  assert.deepEqual(tally(games), [
    { place: "Steam", here: 1, away: 2 },
    { place: "Steam family", here: 0, away: 1 },
    { place: "Riot Games", here: 1, away: 0 },
    { place: "Folders on this PC", here: 1, away: 0 },
  ]);
  assert.deepEqual(tally([]), []);
});

test("US-021: a day is named by the stretch of time it lies in", () => {
  const names = [0, 6, 7, 26, 27, 300, 361, 500].map((days) => span(before(days), now));
  assert.deepEqual(names, ["This week", "This week", "This month", "This month", "November", "March", "2025", "2025"]);
  assert.equal(span(new Date(2026, 10, 20).toISOString(), new Date(2027, 0, 10)), "November");
});

test("US-021: how long ago is told in calendar days, so late last night was yesterday", () => {
  const words = [0, 1, 13, 14, 60, 364, 365, 800].map((days) => ago(before(days), now));
  assert.deepEqual(words, ["Today", "Yesterday", "13 days ago", "2 weeks ago", "2 months ago", "12 months ago", "A year ago", "2 years ago"]);
});

test("US-021: the history names each stretch once and ends with what was never played", () => {
  const games = [game("old", { played: before(500) }), game("never"), game("today", { played: before(0) }), game("monday", { played: before(5) })];
  assert.deepEqual(ids(history(games, now)), ["This week", "today", "monday", "2025", "old", "Never played", "never"]);
});

test("US-021: the side list holds what is installed or on its way, and the rest when it is asked for", () => {
  const games = [game("here"), game("away", { installed: false, steam: 8 }), game("coming", { installed: false, steam: 7 })];
  const on = new Set(["steam:7"]);
  assert.deepEqual(ids(listed(games, on)), ["here", "coming"]);
  assert.deepEqual(ids(listed(games, on, "size")), ["here", "coming"]);
  assert.deepEqual(ids(listed(games, on, "all")), ["here", "away", "coming"]);
  assert.deepEqual(ids(listed(games, on, "away")), ["here", "away", "coming"]);
});

test("US-021a: downloads stand on top until they are played or two weeks old", () => {
  const games = [
    game("coming", { installed: false, steam: 7 }), game("away", { installed: false, steam: 8 }),
    game("new", { fetched: before(3), played: before(9) }), game("newer", { fetched: before(1) }),
    game("played", { fetched: before(3), played: before(2) }), game("old", { fetched: before(20) }),
    game("removed", { installed: false, fetched: before(1) }),
    game("loading", { installed: false, source: "Epic Games", epic: "Otter" }),
  ];
  const expected = ["Downloads", "coming", "loading", "newer", "new", "This week", "played", "Never played", "old", "away", "removed"];
  assert.deepEqual(ids(history(games, now, new Set(["steam:7", "epic:Otter"]))), expected);
});

test("US-021: before anything was played every game stands under one heading, installed ones first", () => {
  const games = [game("away", { installed: false }), game("b"), game("a", { source: "Epic Games" })];
  assert.deepEqual(ids(history(games, now)), ["Never played", "a", "b", "away"]);
  assert.deepEqual(history([], now), []);
});

test("US-014: unplayed are installed Steam games without a session, shortest first, once anything was played", () => {
  const games = [
    game("long", { length: 90_000 }), game("unknown"), game("short", { length: 9000 }),
    game("away", { installed: false }), game("epic", { source: "Epic Games" }),
  ];
  assert.deepEqual(ids(unplayed(games)), []);
  assert.deepEqual(ids(unplayed([...games, game("played", { played: before(3) })])), ["short", "long", "unknown"]);
  const begun = games.map((g) => (g.id === "short" ? { ...g, played: before(0) } : g));
  assert.deepEqual(ids(unplayed(begun, ["short"])), ["short", "long", "unknown"]);
});

test("US-015: the choices of the search pick and order", () => {
  const games = [game("b", { size: 5, length: 3600 }), game("a", { size: 9 }), game("c", { source: "Riot Games", installed: false, favourite: true })];
  const pick = (id) => ids(games.filter(choice(id).has).sort(choice(id).order));
  assert.deepEqual(pick("all"), ["c", "a", "b"]);
  assert.deepEqual(pick("size"), ["a", "b"]);
  assert.deepEqual(pick("short"), ["b"]);
  assert.deepEqual(pick("away"), ["c"]);
  assert.deepEqual(pick("from Riot Games"), ["c"]);
  assert.equal(choice(null), undefined);
});

test("US-041: a launcher only installs its own entry of a game", () => {
  assert.equal(entry({ source: "Steam", steam: 7 }), "steam:7");
  assert.equal(entry({ source: "Steam", steam: 0 }), "");
  assert.equal(entry({ source: "Heuristic Scan", steam: 7 }), "");
  assert.equal(entry({ source: "Epic Games", steam: 7, epic: "Otter" }), "epic:Otter");
  assert.equal(entry({ source: "Epic Games", steam: 7, epic: "" }), "");
  assert.equal(entry({ source: "Battle.net", steam: 7, battleNet: "otter" }), "battlenet:otter");
});

test("US-061: games of the Steam account and its family can be switched off, and those of nobody here leave once it is known whose they are", () => {
  const away = (id, more) => game(id, { cover: "c", words: id, steam: id.length, epic: "", installed: false, ...more });
  const games = [away("owned", { owned: true }), away("fam", { family: true }), away("nobodys"), away("here", { installed: true }), away("riot", { source: "Riot Games" }), away("plain", { source: "Heuristic Scan" })];
  const at = (options, installing = new Set()) => ids(shown(games, installing, options));
  assert.deepEqual(at({ steam: true, knows: true }), ["owned", "fam", "here", "riot", "plain"]);
  assert.deepEqual(at({ steam: true, knows: false }), ["owned", "fam", "nobodys", "here", "riot", "plain"]);
  assert.deepEqual(at({ steam: false, knows: true }), ["here", "riot", "plain"]);
  assert.deepEqual(at({ steam: false, knows: true }, new Set(["steam:3", "steam:7"])), ["fam", "nobodys", "here", "riot", "plain"]);
});

test("US-041b: a game that is only owned on Epic can be switched off and gives way to the same game from elsewhere", () => {
  const on = (id, more) => game(id, { cover: "c", words: id, steam: 0, epic: "", ...more });
  const epic = (id, more) => on(id, { source: "Epic Games", epic: id, installed: false, ...more });
  const games = [epic("otter"), epic("here", { installed: true }), epic("7", { steam: 7 }), on("seven", { steam: 7 }), epic("both"), on("both", { id: "steam", installed: false, owned: true })];
  const at = (options, installing = new Set()) => ids(shown(games, installing, options));
  assert.deepEqual(at({ steam: true }), ["otter", "here", "seven", "steam"]);
  assert.deepEqual(at({ steam: false }), ["otter", "here", "seven", "both"]);
  assert.deepEqual(at({ steam: false, epic: false }), ["here", "seven"]);
  assert.deepEqual(at({ steam: false, epic: false }, new Set(["epic:otter"])), ["otter", "here", "seven"]);
});
