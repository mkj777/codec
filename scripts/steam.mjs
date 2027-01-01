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

function write(game, state) {
  const manifest = path.join(place(game), `appmanifest_${game.SteamID}.acf`);
  if (state === "gone") {
    rmSync(folder(game), { recursive: true, force: true });
    rmSync(manifest, { force: true });
    return;
  }
  mkdirSync(folder(game), { recursive: true });
  writeFileSync(path.join(folder(game), "game.exe"), "");
  const fields = { appid: game.SteamID, name: game.Name, StateFlags: state === "loading" ? 1026 : 4, installdir: game.SteamID, BytesToDownload: game.FolderSize, BytesDownloaded: Math.round((game.FolderSize * percent) / 100) };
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
