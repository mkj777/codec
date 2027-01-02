// Builds a made-up Steam next to a copy of the demo library, and changes its games the way Steam does.
// node scripts/steam.mjs <copy of demo>                                  two library folders with every installed game
// node scripts/steam.mjs <copy of demo> <app id> loading|installed|gone [percent]  what Steam would leave on the disk
// node scripts/steam.mjs <copy of demo> <app id> owned|family|none [name]          who in the Steam family has the game
// node scripts/steam.mjs <copy of demo> account <id>                               switches to account 1001 or 1002, 0 signs out
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { crc32 } from "node:zlib";

const [data, only, state = "installed", percent = 0] = process.argv.slice(2);
const root = path.resolve(data, "steam");
const libraries = [root, path.join(root, "second")];
const file = path.join(data, "library.json");
const games = JSON.parse(readFileSync(file, "utf8"));
const steam = games.filter((game) => game.SteamID);
const place = (game) => path.join(libraries[game.SteamID % 2], "steamapps");
const folder = (game) => path.join(place(game), "common", String(game.SteamID));

const list = (game) => path.join(place(game), "downloading", `state_${game.SteamID}_${game.SteamID}.patch`);

/** A depot of 100 equal chunks and the list of those that arrived, in the formats `app/src/download.rs` reads. */
function download(game, size) {
  const number = (value) => (value < 128 ? [value] : [(value % 128) | 128, ...number(Math.floor(value / 128))]);
  const field = (id, bytes) => Buffer.from([(id << 3) | 2, ...number(bytes.length), ...bytes]);
  const head = (...values) => Buffer.from(Uint32Array.from(values).buffer);
  const names = Array.from({ length: 100 }, (_, i) => Buffer.alloc(20, i + 1));
  const file = field(1, Buffer.concat(names.map((name) => field(6, [...field(1, name), 4 << 3, ...number(Math.round(size / 100)), 5 << 3, ...number(Math.round(size / 200))]))));
  mkdirSync(path.join(root, "depotcache"), { recursive: true });
  mkdirSync(path.dirname(list(game)), { recursive: true });
  writeFileSync(path.join(root, "depotcache", `${game.SteamID}_1.manifest`), Buffer.concat([head(0x71f617d0, file.length), file]));
  const arrived = names.slice(0, percent).map((name) => Buffer.concat([name, head(260)]));
  writeFileSync(list(game), Buffer.concat([Buffer.from("MO42"), head(0, 1, 0, 0, 0), ...arrived]));
}

function write(game, state) {
  const manifest = path.join(place(game), `appmanifest_${game.SteamID}.acf`);
  if (state === "gone") {
    rmSync(folder(game), { recursive: true, force: true });
    rmSync(manifest, { force: true });
    return;
  }
  mkdirSync(folder(game), { recursive: true });
  writeFileSync(path.join(folder(game), "game.exe"), "");
  const size = game.FolderSize || 8e9;
  if (state === "loading") download(game, size);
  else rmSync(list(game), { force: true });
  const fields = { appid: game.SteamID, name: game.Name, StateFlags: state === "loading" ? 1026 : 4, installdir: game.SteamID, SizeOnDisk: state === "loading" ? 0 : size, BytesToDownload: Math.round(size / 2), BytesToStage: size, BytesDownloaded: 0 };
  writeFileSync(manifest, `"AppState"\n{\n${Object.entries(fields).map(([name, value]) => `\t"${name}"\t\t"${value}"\n`).join("")}}\n`);
}

const accounts = { 1001: "Sample Player", 1002: "Second Player" };
const family = [2358720, 870780, 2246340, 292030, 582010, 1426210, 1623730];
const redistributables = { id: 228980, name: "Steamworks Common Redistributables", type: "Tool" };
const ownership = path.join(root, "ownership.json");
const number = (value) => Buffer.from(Uint32Array.of(value).buffer);
const zero = (bytes) => Buffer.alloc(bytes);

/** Values the way Steam's binary files hold them. With a list of names each name is written as its place in that list. */
function binary(values, names) {
  const parts = Object.entries(values).map(([name, value]) => {
    if (names && !names.includes(name)) names.push(name);
    const head = (kind) => Buffer.concat([Buffer.from([kind]), names ? number(names.indexOf(name)) : Buffer.from(`${name}\0`)]);
    if (typeof value === "object") return Buffer.concat([head(0), binary(value, names)]);
    return Buffer.concat(typeof value === "string" ? [head(1), Buffer.from(`${value}\0`)] : [head(2), number(value)]);
  });
  return Buffer.concat([...parts, Buffer.from([8])]);
}

/** Hides a licence file behind the numbers that begin with the account id, `ran1` from Numerical Recipes. */
function mask(content, account) {
  let state = account;
  const next = () => (state = Number((16807n * BigInt(state)) % 2147483647n));
  const shuffled = Array.from({ length: 40 }, next).slice(8).reverse();
  let last = shuffled[0];
  return content.map((byte) => {
    const place = Math.floor(last / 67108864);
    last = shuffled[place];
    shuffled[place] = next();
    return byte ^ (32 + (last % 95));
  });
}

function licenses(account, owned, lent) {
  const variable = (value) => (value < 128 ? [value] : [(value % 128) | 128, ...variable(Math.floor(value / 128))]);
  const license = (packageId, owner, flags) => {
    const fields = [[1, packageId], [7, flags], [9, 1], [12, owner], [17, 99]].flatMap(([id, value]) => [...variable(id << 3), ...variable(value)]);
    return [(2 << 3) | 2, ...variable(fields.length), ...fields];
  };
  const message = Buffer.from([1 << 3, 1, ...license(0, account, 0), ...owned.flatMap((id) => license(id, account, 0)), ...lent.flatMap((id) => license(id, 1003, 0x4000))]);
  return mask(Buffer.concat([message, number(crc32(message))]), account);
}

const shardOf = (id) => {
  let hash = Math.imul(id ^ (id >>> 16), 0x85ebca6b);
  hash = Math.imul(hash ^ (hash >>> 13), 0xc2b2ae35);
  return (hash ^ (hash >>> 16)) & 255;
};

function shard(place, apps) {
  const names = [];
  let offset = 0;
  const entries = apps.map(({ id, name, type }) => {
    const content = Buffer.concat([zero(20), binary({ appinfo: { appid: id, common: { name, type } } }, names)]);
    const summary = Buffer.concat([zero(4 + 4 + 8 + 1 + 20), number(1), number(0), zero(1), number(0), zero(12), zero(1), zero(1)]);
    const index = Buffer.concat([number(id), number(offset), number(content.length), number(summary.length), summary]);
    offset += content.length;
    return { index, content };
  });
  const index = Buffer.concat(entries.map((entry) => entry.index));
  const texts = Buffer.from(names.map((name) => `${name}\0`).join(""));
  const header = Buffer.concat([0x756442a, 1, place, 256, apps.length, index.length, names.length, texts.length, offset, crc32(Buffer.concat([index, texts]))].map(number));
  return Buffer.concat([header, number(crc32(header)), index, texts, ...entries.map((entry) => entry.content)]);
}

/** What Steam knows about its account: who is signed in, the licences, the packages, the apps and the achievements. */
function writeAccount(known) {
  const put = (content, ...names) => {
    mkdirSync(path.dirname(path.join(root, ...names)), { recursive: true });
    writeFileSync(path.join(root, ...names), content);
  };
  const text = (name, values, depth = "") => {
    const lines = Object.entries(values).map(([key, value]) => (typeof value === "object" ? text(key, value, `${depth}\t`) : `${depth}\t"${key}"\t\t"${value}"\n`));
    return `${depth}"${name}"\n${depth}{\n${lines.join("")}${depth}}\n`;
  };
  const apps = known.apps;
  put(JSON.stringify(known, null, 1), "ownership.json");
  const packages = apps.map(({ id }) => Buffer.concat([number(id), zero(32), binary({ [id]: { packageid: id, appids: { 0: id } } })]));
  put(Buffer.concat([number(0x6565528), number(1), ...packages, number(0xffffffff)]), "appcache", "packageinfo.vdf");
  for (const place of new Set(apps.map(({ id }) => shardOf(id)))) {
    put(shard(place, apps.filter(({ id }) => shardOf(id) === place)), "appcache", "appinfo", `appinfo_${place.toString(16).padStart(2, "0")}.vdf`);
  }
  for (const [id, { owned, lent }] of Object.entries(known.accounts)) put(licenses(Number(id), owned, lent), "userdata", id, "config", "licensecache");
  const users = Object.entries(accounts).map(([id, name]) => [76561197960265728n + BigInt(id), { AccountName: `player${id}`, PersonaName: name }]);
  put(text("users", Object.fromEntries(users)), "config", "loginusers.vdf");
  put(text("Steam", { ActiveUser: known.active, AutoLoginUser: known.active ? `player${known.active}` : "" }), "registry.vdf");
}

function writeAchievements(game) {
  const total = game.SteamAchievementsTotal ?? 0;
  if (!total) return;
  const groups = Array.from({ length: Math.ceil(total / 32) }, (_, i) => ({ size: Math.min(32, total - i * 32), done: Math.max(0, Math.min(32, (game.SteamAchievementsUnlocked ?? 0) - i * 32)) }));
  const bits = (group) => Object.fromEntries(Array.from({ length: group.size }, (_, i) => [i, { name: `ACH_${i}` }]));
  const stats = path.join(root, "appcache", "stats");
  mkdirSync(stats, { recursive: true });
  writeFileSync(path.join(stats, `UserGameStatsSchema_${game.SteamID}.bin`), binary({ [game.SteamID]: { stats: Object.fromEntries(groups.map((group, i) => [i + 1, { type: "4", bits: bits(group) }])) } }));
  const reached = Object.fromEntries(groups.map((group, i) => [i + 1, { data: 2 ** group.done - 1 }]));
  writeFileSync(path.join(stats, `UserGameStats_1001_${game.SteamID}.bin`), binary({ cache: { crc: 1, PendingChanges: 0, ...reached } }));
}

if (only === "account") {
  const known = JSON.parse(readFileSync(ownership, "utf8"));
  writeAccount({ ...known, active: Number(state) });
} else if (["owned", "family", "none"].includes(state)) {
  const known = JSON.parse(readFileSync(ownership, "utf8"));
  const id = Number(only);
  if (!known.apps.some((app) => app.id === id)) known.apps.push({ id, name: percent || `Game ${id}`, type: "Game" });
  const mine = known.accounts[known.active];
  for (const list of ["owned", "lent"]) mine[list] = mine[list].filter((other) => other !== id);
  if (state !== "none") mine[state === "owned" ? "owned" : "lent"].push(id);
  writeAccount(known);
} else if (only) {
  write(steam.find((game) => game.SteamID === Number(only)), state);
} else {
  for (const library of libraries) mkdirSync(path.join(library, "steamapps"), { recursive: true });
  const list = libraries.map((library, i) => `\t"${i}"\n\t{\n\t\t"path"\t\t"${library.replaceAll("\\", "\\\\")}"\n\t}\n`);
  writeFileSync(path.join(root, "steamapps", "libraryfolders.vdf"), `"libraryfolders"\n{\n${list.join("")}}\n`);
  const ids = steam.map((game) => game.SteamID);
  const owned = ids.filter((id) => !family.includes(id));
  writeAccount({
    active: 1001,
    accounts: { 1001: { owned: [...owned, redistributables.id], lent: family }, 1002: { owned: [...ids.slice(0, 6), 292030], lent: [] } },
    apps: [...steam.map((game) => ({ id: game.SteamID, name: game.Name, type: "Game" })), redistributables],
  });
  const settings = path.join(data, "settings.json");
  const kept = existsSync(settings) ? JSON.parse(readFileSync(settings, "utf8")) : {};
  writeFileSync(settings, JSON.stringify({ ...kept, SteamAccountName: accounts[1001], KnowsSteamLibrary: true }, null, 1));
  for (const game of steam) {
    game.IsSteamOwned = owned.includes(game.SteamID);
    game.IsSteamFamily = !game.IsSteamOwned;
    writeAchievements(game);
    if (!game.IsInstalled) continue;
    game.FolderLocation = folder(game);
    write(game, "installed");
  }
  writeFileSync(file, JSON.stringify(games, null, 1));
}
