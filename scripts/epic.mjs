// Builds a made-up Epic Games Launcher next to a copy of the demo library, and changes its games the way the launcher does.
// node scripts/epic.mjs <copy of demo>                                  some games of the library become Epic's
// node scripts/epic.mjs <copy of demo> <app> loading|paused|installed|updating|gone [percent]  what the launcher would leave on the disk
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, rmSync, truncateSync, writeFileSync } from "node:fs";
import path from "node:path";

const [data, only, state = "installed", percent = 0] = process.argv.slice(2);
const root = path.resolve(data, "epic");
const at = (...names) => path.join(root, ...names);
const log = at("installations.jsonl");
const SIZE = 2_600_000_000;

const games = [
  { app: "Otter", steam: 1145360, state: "installed" },
  { app: "Heron", steam: 367520, state: "installed", plain: true },
  { app: "Lynx", steam: 504230, state: "updating" },
  { app: "Badger", steam: 268910, state: "owned" },
  { app: "Marten", steam: 1092790, state: "owned" },
  { app: "Stoat", steam: 782330, state: "owned", fresh: true },
  { app: "Plugin", title: "Made-up plugin", state: "installed", categories: ["addons"], parent: "install-Otter" },
  { app: "UE_5.9", title: "Unreal Engine", state: "installed", categories: ["engines"], space: "ue" },
];
const space = (game) => game.space ?? `space-${game.app.toLowerCase()}`;
const item = (game) => `item-${game.app.toLowerCase()}`;
const folder = (game) => at("games", game.app);
const append = (line) => writeFileSync(log, `${JSON.stringify({ writtenAt: new Date().toISOString(), ...line })}\n`, { flag: "a" });

/** A sparse file claims its size without taking the room. */
function fill(game, share) {
  mkdirSync(path.join(folder(game), ".egstore"), { recursive: true });
  writeFileSync(path.join(folder(game), "game.exe"), "");
  const big = path.join(folder(game), "data.pak");
  writeFileSync(big, "");
  execFileSync("fsutil", ["sparse", "setflag", big]);
  truncateSync(big, Math.round(SIZE * share));
}

const line = (game, more) => append({
  installationId: `install-${game.app}`, artifactId: game.app, namespace: space(game), itemId: item(game), dir: folder(game),
  launchExecutable: "game.exe", ...(game.parent && { parentInstallationId: game.parent }), ...more,
});
const queue = (...operations) => writeFileSync(at("download", "queue.json"), JSON.stringify(operations));

function write(game, state) {
  if (state === "gone") {
    append({ installationId: `install-${game.app}`, deleted: true });
    rmSync(folder(game), { recursive: true, force: true });
    queue();
  } else if (state === "loading" || state === "paused") {
    if (!existsSync(folder(game))) line(game, { complete: false, pendingVersion: "1.0" });
    fill(game, percent / 100);
    queue({
      app_id: { namespace: space(game), itemId: item(game), appName: game.app },
      kind: "Install", state: state === "paused" ? "Paused" : "Active", dir: folder(game), expected_bytes: SIZE,
    });
  } else if (state !== "owned") {
    fill(game, 1);
    line(game, state === "updating" ? { complete: false, version: "1.0", pendingVersion: "1.1" } : { complete: true, version: "1.0" });
    queue();
  }
}

if (only) {
  write(games.find((game) => game.app === only), state);
} else {
  rmSync(root, { recursive: true, force: true });
  for (const made of [at("download"), at("cache", "prod", "account", "player")]) mkdirSync(made, { recursive: true });
  const file = path.join(data, "library.json");
  let library = JSON.parse(readFileSync(file, "utf8"));
  writeFileSync(log, `${JSON.stringify({ schemaVersion: 1 })}\n`);
  for (const game of games) {
    const entry = library.find((entry) => game.steam && entry.SteamID === game.steam);
    game.title ??= entry.Name;
    write(game, game.state);
    if (!entry) continue;
    if (game.fresh) {
      library = library.filter((other) => other !== entry);
      continue;
    }
    entry.IsInstalled = game.state !== "owned";
    entry.SteamID = null;
    entry.IsSteamOwned = false;
    if (game.plain) {
      Object.assign(entry, { ImportedFrom: "Heuristic Scan", FolderLocation: folder(game), Executable: path.join(folder(game), "game.exe"), IsFavorite: true });
    } else {
      Object.assign(entry, { ImportedFrom: "Epic Games", EpicAppId: game.app, FolderLocation: game.state === "owned" ? "" : folder(game), Executable: "", LaunchScript: null });
    }
  }
  const items = games.map((game) => [item(game), {
    item: { title: game.title, namespace: space(game), mainGameItem: game.parent ? { id: "item-otter" } : null, categories: (game.categories ?? ["games"]).map((path) => ({ path })) },
  }]);
  writeFileSync(at("cache", "prod", "catalog-cache.json"), JSON.stringify({ items: Object.fromEntries(items) }));
  const owned = games.filter((game) => !game.categories);
  const list = owned.map((game) => ({ appId: { namespace: space(game), itemId: item(game), appName: game.app }, title: game.title, owned: true }));
  writeFileSync(at("cache", "prod", "account", "player", "library-cache.json"), JSON.stringify({ items: list }));
  writeFileSync(file, JSON.stringify(library, null, 1));
}
