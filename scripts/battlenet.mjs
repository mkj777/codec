// Builds a made-up Battle.net next to a copy of the demo library, and changes its games the way Battle.net does.
// node scripts/battlenet.mjs <copy of demo>                                  some games of the library become Battle.net's
// node scripts/battlenet.mjs <copy of demo> <uid> loading|paused|installed|updating|removing|gone [percent]
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, rmSync, truncateSync, writeFileSync } from "node:fs";
import path from "node:path";

const [data, only, state = "installed", percent = 0] = process.argv.slice(2);
const root = path.resolve(data, "battlenet");
const at = (...names) => path.join(root, ...names);
const notes = at("state.json");
const SIZE = 5_700_000_000;

const games = [
  { uid: "otter", start: "Ott", steam: 1145360, state: "installed" },
  { uid: "heron", start: "Her", steam: 367520, state: "installed", plain: true },
  { uid: "lynx", start: "Lyn", steam: 504230, state: "updating" },
  { uid: "badger_retail", start: "BadC", steam: 268910, state: "gone" },
  { uid: "marten", start: "Mart", steam: 1092790, state: "installed", folder: "meadow", edition: "_retail_" },
  { uid: "marten_classic", start: "MartC", title: "Inscryption Classic", state: "installed", folder: "meadow", edition: "_classic_" },
  { uid: "stoat", start: "Sto", steam: 782330, state: "gone", fresh: true },
];
const folder = (game) => at("games", game.folder ?? game.uid);
const own = (game) => path.join(folder(game), game.edition ?? "");

const number = (value) => (value < 128 ? [value] : [(value % 128) | 128, ...number(Math.floor(value / 128))]);
const count = (id, value) => Buffer.from([...number(id << 3), ...number(value)]);
const bytes = (id, ...parts) => {
  const content = Buffer.concat(parts.map((part) => Buffer.from(part)));
  return Buffer.concat([Buffer.from([...number((id << 3) | 2), ...number(content.length)]), content]);
};
const share = (id, value) => {
  const double = Buffer.alloc(8);
  double.writeDoubleLE(value);
  return Buffer.concat([Buffer.from(number((id << 3) | 1)), double]);
};

/** One product in the list, with the fields `app/src/battlenet.rs` and `BattleNetFiles.cs` read. */
function product({ uid, folder, edition, region = "eu", installed = 1, total = 0, left = 0, progress = installed, operation }) {
  return bytes(1,
    bytes(1, uid), bytes(2, uid.slice(0, 3)),
    bytes(3, bytes(1, folder.replaceAll("\\", "/")), bytes(2, region), ...(edition ? [bytes(13, edition)] : [])),
    bytes(4, bytes(1, count(1, installed), count(2, installed)), bytes(4, share(2, progress), count(4, total), count(5, left))),
    ...(operation === undefined ? [] : [bytes(5, count(1, operation))]));
}

/** A sparse file claims its size without taking the room. */
function fill(game, share) {
  mkdirSync(own(game), { recursive: true });
  writeFileSync(path.join(own(game), "game.exe"), "");
  const big = path.join(own(game), "data.bin");
  writeFileSync(big, "");
  execFileSync("fsutil", ["sparse", "setflag", big]);
  truncateSync(big, Math.round(SIZE * share));
}

/** As Battle.net does, the list is not written while a game loads, only when its state changes. */
function write(all, game, state) {
  const before = all[game.uid];
  const entry = { uid: game.uid, folder: folder(game), edition: game.edition };
  const done = Number(percent) / 100;
  if (state === "gone") {
    delete all[game.uid];
    rmSync(own(game), { recursive: true, force: true });
  } else if (state === "loading") {
    fill(game, done);
    all[game.uid] = { ...entry, installed: 0, operation: 0 };
  } else if (state === "paused") {
    fill(game, done);
    all[game.uid] = { ...entry, installed: 0, progress: done, total: SIZE, left: Math.round(SIZE * (1 - done)) };
  } else if (state === "removing") all[game.uid] = { ...before, operation: 3 };
  else {
    fill(game, 1);
    all[game.uid] = { ...entry, ...(state === "updating" && { operation: 0 }) };
  }
  return JSON.stringify(before) !== JSON.stringify(all[game.uid]);
}

const list = (all) => {
  const app = product({ uid: "battle.net", folder: at("App"), region: "us" });
  const agent = product({ uid: "agent", folder: at("Agent"), region: "us" });
  writeFileSync(at("Agent", "product.db"), Buffer.concat([agent, app, ...Object.values(all).map(product), bytes(8, bytes(1, "bdko"))]));
  writeFileSync(notes, JSON.stringify(all));
};

function store(content) {
  const text = JSON.stringify(content);
  const hash = createHash("md5").update(text).digest("hex");
  const place = at("Cache", hash.slice(0, 2), hash.slice(2, 4));
  mkdirSync(place, { recursive: true });
  writeFileSync(path.join(place, hash), text);
  return hash;
}

if (only) {
  const all = JSON.parse(readFileSync(notes, "utf8"));
  if (write(all, games.find((game) => game.uid === only), state)) list(all);
} else {
  rmSync(root, { recursive: true, force: true });
  for (const made of ["Agent", "App", "Cache"]) mkdirSync(at(made), { recursive: true });
  const file = path.join(data, "library.json");
  let library = JSON.parse(readFileSync(file, "utf8"));
  const all = {};
  for (const game of games) {
    const entry = library.find((entry) => game.steam && entry.SteamID === game.steam);
    game.title ??= entry.Name;
    write(all, game, game.state);
    if (!entry) continue;
    if (game.fresh) {
      library = library.filter((other) => other !== entry);
      continue;
    }
    Object.assign(entry, { IsInstalled: game.state !== "gone", SteamID: null, IsSteamOwned: false, LaunchScript: null });
    if (game.plain) {
      Object.assign(entry, { ImportedFrom: "Heuristic Scan", FolderLocation: own(game), Executable: path.join(own(game), "game.exe"), IsFavorite: true });
    } else {
      Object.assign(entry, { ImportedFrom: "Battle.net", BattleNetUid: game.uid, BattleNetStartName: game.start, FolderLocation: existsSync(own(game)) ? own(game) : "", Executable: "" });
    }
  }
  const fragment = store({
    fragment_id: "games",
    products: games.map((game) => ({ id: game.start, base: { name: `games#${game.uid}`, types: { retail: { uid: game.uid } } } })),
    strings: { default: Object.fromEntries(games.map((game) => [`games#${game.uid}`, game.title])) },
  });
  store({ fragment_id: "default", fragments: [{ name: "games", hash: fragment }] });
  list(all);
  writeFileSync(at("Battle.net.config"), JSON.stringify({ Client: {} }));
  writeFileSync(file, JSON.stringify(library, null, 1));
}
