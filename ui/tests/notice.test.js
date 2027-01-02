import assert from "node:assert/strict";
import { registerHooks } from "node:module";
import { test } from "node:test";

registerHooks({
  resolve: (name, context, next) =>
    next(name === "react" ? "preact/compat" : name.startsWith("./") && context.parentURL.includes("/src/") ? `${name}.ts` : name, context),
});
const { collect, receive, scan, share, useApp } = await import("../src/store.ts");
const { useNotices } = await import("../src/notice.ts");

const report = (more) =>
  receive({ on: "import", active: true, scanning: true, background: false, queued: 0, processing: 0, added: 0, skipped: 0, failed: 0, outcome: "None", issues: [], ...more });
const ended = (outcome, more) => report({ active: false, scanning: false, outcome, ...more });
const cards = () => useNotices.getState().notices.filter((n) => !n.leaving).map((n) => `${n.kind}: ${n.text}`);

test("a search has one notice from its start to its result, and again for the next search", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  for (const [outcome, more, result] of [
    ["Completed", { added: 2 }, "done: Scan complete"],
    ["Incomplete", { issues: [{ name: "A", reason: "B" }] }, "warning: Scan finished with gaps"],
    ["Stopped", {}, "error: The scan failed"],
  ]) {
    scan();
    assert.deepEqual(cards(), ["working: Looking for games"]);
    report({ queued: 1, added: 1 });
    assert.deepEqual(cards(), ["working: Adding games, 50%"]);
    report({ queued: 3, added: 1 });
    assert.deepEqual(cards(), ["working: Adding games, 50%"]);
    ended(outcome, more);
    assert.deepEqual(cards(), [result]);
    assert.equal(useNotices.getState().notices.length, 1);
  }
});

test("a search in the background that finds nothing says nothing and leaves no old result", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  scan();
  ended("Completed");
  report({ background: true });
  ended("Completed", { background: true });
  assert.deepEqual(cards(), []);
});

test("a game that leaves the disk says so, and its page closes when the game leaves the library with it", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const record = { Id: "a", Name: "Portal", ImportedFrom: "Steam", SteamID: 400, IsInstalled: true, IsSteamOwned: true, IsSteamFamily: false, LibCapsuleCache: "c" };
  const left = { on: "game", id: "a", set: { IsInstalled: false } };
  const account = { SteamAccountName: "player", KnowsSteamLibrary: true, ShowOwnedSteamGames: true };
  const cases = [[{}, {}, "a"], [{ ShowOwnedSteamGames: false }, {}, null], [{}, { IsSteamOwned: false }, null], [{}, { IsSteamOwned: false, IsSteamFamily: true }, "a"]];
  for (const [settings, rights, page] of cases) {
    receive({ on: "game", id: "a", set: { ...record, ...rights } });
    useApp.setState({ game: "a", settings: { ...account, ...settings } });
    receive(left);
    assert.equal(useApp.getState().game, page);
    assert.deepEqual(cards(), ["done: Uninstalled"]);
    t.mock.timers.tick(5000);
  }
  receive({ on: "game", id: "a", set: record });
  useApp.setState({ game: null });
  receive(left);
  assert.deepEqual(cards(), []);
});

test("a finished download counts as installing until the core has looked", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const installing = () => useApp.getState().installing.map((g) => g.id);
  receive({ on: "installing", launcher: "steam", games: [{ launcher: "steam", id: "400", done: 0, total: 0, share: 0, speed: 0 }] });
  t.mock.timers.tick(10_000);
  assert.deepEqual(installing(), ["400"]);
  receive({ on: "installing", launcher: "steam", games: [] });
  assert.deepEqual(installing(), ["400"]);
  t.mock.timers.tick(10_000);
  assert.deepEqual(installing(), []);
});

test("a finished download keeps its full grace while another one reports", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const installing = () => useApp.getState().installing.map((g) => g.id);
  const at = (id, done) => ({ launcher: "steam", id, done, total: 10, share: done / 10, speed: 1 });
  receive({ on: "installing", launcher: "steam", games: [at("400", 1), at("500", 1)] });
  receive({ on: "installing", launcher: "steam", games: [at("500", 2)] });
  t.mock.timers.tick(3000);
  receive({ on: "installing", launcher: "steam", games: [at("500", 3)] });
  assert.deepEqual(installing(), ["400", "500"]);
  t.mock.timers.tick(1000);
  assert.deepEqual(installing(), ["500"]);
  receive({ on: "installing", launcher: "steam", games: [] });
  t.mock.timers.tick(4000);
  assert.deepEqual(installing(), []);
});

test("US-041: a game on its way says how much is there until its full size is known", () => {
  const install = { launcher: "battlenet", id: "otter", done: 2.5 * 1024 ** 3, total: 0, share: 0, speed: 0 };
  assert.equal(share(install), "2.5 GB");
  assert.equal(share({ ...install, total: 5 * 1024 ** 3, share: 0.5 }), "50%");
});

test("what one launcher reports leaves the games of another alone", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const installing = () => useApp.getState().installing.map((g) => `${g.launcher} ${g.id}`);
  const at = (launcher, id) => ({ launcher, id, done: 1, total: 10, share: 0.1, speed: 1 });
  receive({ on: "installing", launcher: "steam", games: [at("steam", "7")] });
  receive({ on: "installing", launcher: "other", games: [at("other", "7")] });
  receive({ on: "installing", launcher: "steam", games: [] });
  t.mock.timers.tick(5000);
  assert.deepEqual(installing(), ["other 7"]);
  receive({ on: "installing", launcher: "other", games: [] });
  t.mock.timers.tick(5000);
  assert.deepEqual(installing(), []);
});

test("US-061: a family game never counts as owned, and its mark goes as soon as the player buys it", () => {
  const rights = () => useApp.getState().games.filter((g) => g.id === "shared").map((g) => [g.family, g.owned]);
  receive({ on: "game", id: "shared", set: { Id: "shared", Name: "Shared", ImportedFrom: "Steam", IsInstalled: true, IsSteamFamily: true } });
  assert.deepEqual(rights(), [[true, false]]);
  receive({ on: "game", id: "shared", set: { IsSteamFamily: false, IsSteamOwned: true } });
  assert.deepEqual(rights(), [[false, true]]);
});

test("US-004: messages about hundreds of games are worked off in one go, and any other message keeps its turn", (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const crowd = () => useApp.getState().games.filter((g) => g.id.startsWith("crowd"));
  let changes = 0;
  const stop = useApp.subscribe((s, before) => s.games !== before.games && changes++);
  for (let i = 0; i < 300; i++) {
    collect({ on: "game", id: `crowd${i}`, set: { Id: `crowd${i}`, Name: `Crowd ${i}`, IsInstalled: false } });
    collect({ on: "details", id: `crowd${i}`, loading: true });
    collect({ on: "game", id: `crowd${i}`, set: { LibCapsuleCache: "cover.jpg" } });
    if (i) collect({ on: "details", id: `crowd${i}`, loading: false });
  }
  assert.equal(crowd().length, 0);
  t.mock.timers.tick(1000);
  assert.equal(crowd().filter((g) => g.cover && g.name).length, 300);
  assert.equal(changes, 1);
  assert.deepEqual(useApp.getState().loading, ["crowd0"]);

  collect({ on: "game", id: "crowd0", set: { Name: "Renamed" } });
  collect({ on: "gone", id: "crowd1" });
  assert.deepEqual([crowd().length, crowd()[0].name], [299, "Renamed"]);
  stop();
});
