// Builds a made-up Steam next to a copy of the demo library, and changes its games the way Steam does.
// node scripts/steam.mjs <copy of demo>                                  two library folders with every installed game
// node scripts/steam.mjs <copy of demo> <app id> loading|installed|gone [percent]  what Steam would leave on the disk
import { mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";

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

if (only) {
  write(steam.find((game) => game.SteamID === Number(only)), state);
} else {
  for (const library of libraries) mkdirSync(path.join(library, "steamapps"), { recursive: true });
  const list = libraries.map((library, i) => `\t"${i}"\n\t{\n\t\t"path"\t\t"${library.replaceAll("\\", "\\\\")}"\n\t}\n`);
  writeFileSync(path.join(root, "steamapps", "libraryfolders.vdf"), `"libraryfolders"\n{\n${list.join("")}}\n`);
  for (const game of steam) {
    game.IsSteamOwned = true;
    if (!game.IsInstalled) continue;
    game.FolderLocation = folder(game);
    write(game, "installed");
  }
  writeFileSync(file, JSON.stringify(games, null, 1));
}
