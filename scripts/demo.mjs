// Fills demo/ with a made-up library of well-known games, so the interface can be tried without a real account.
import { spawn } from "node:child_process";
import { cp, mkdir, writeFile } from "node:fs/promises";
import { existsSync } from "node:fs";
import { createInterface } from "node:readline";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const demo = path.join(root, "demo");

// app id, installed, hours played, days since the last session (0 = never), main story, completionist, size in GB
const games = [
  [1091500, 1, 86, 1, 26, 107, 70.2], [1245620, 1, 143, 2, 60, 134, 48.9], [1145360, 1, 64, 9, 23, 95, 12.4],
  [367520, 1, 41, 30, 27, 64, 7.6], [1030300, 1, 38, 4, 33, 58, 8.1], [1086940, 1, 112, 6, 68, 166, 122.7],
  [1174180, 1, 57, 44, 51, 187, 119.5], [292030, 0, 131, 390, 52, 174, 0], [413150, 1, 210, 3, 53, 160, 0.7],
  [620, 1, 19, 210, 9, 22, 12.1], [220, 0, 14, 900, 13, 21, 0], [1593500, 1, 28, 60, 21, 51, 66.3],
  [2322010, 0, 0, 0, 27, 56, 0], [2215430, 0, 12, 160, 25, 61, 0], [632470, 1, 33, 320, 23, 46, 11.3],
  [504230, 1, 16, 270, 8, 38, 1.2], [268910, 0, 9, 410, 11, 29, 0], [588650, 1, 47, 18, 15, 100, 3.8],
  [1868140, 1, 22, 12, 27, 63, 9.4], [548430, 1, 96, 8, 40, 260, 3.1], [782330, 0, 18, 510, 15, 27, 0],
  [427520, 1, 320, 5, 48, 130, 2.6], [526870, 1, 74, 25, 75, 180, 21.8], [105600, 1, 188, 90, 52, 203, 0.4],
  [892970, 0, 61, 240, 76, 190, 0], [264710, 1, 29, 130, 30, 56, 8.8], [275850, 0, 24, 620, 30, 140, 0],
  [753640, 1, 21, 350, 17, 28, 7.9], [814380, 1, 52, 75, 30, 70, 15.6], [374320, 0, 68, 700, 32, 101, 0],
  [582010, 0, 49, 480, 48, 380, 0], [524220, 1, 37, 190, 22, 62, 42.7], [1687950, 0, 0, 0, 100, 143, 0],
  [2050650, 1, 24, 21, 16, 66, 61.9], [646570, 1, 128, 10, 24, 180, 1.1], [2379780, 1, 92, 1, 31, 170, 0.3],
  [1794680, 1, 35, 95, 28, 102, 1.9], [1092790, 0, 13, 440, 12, 25, 0], [730, 1, 640, 7, 0, 0, 58.4],
  [570, 0, 210, 1200, 0, 0, 0], [553850, 1, 45, 14, 13, 126, 134.6], [1966720, 1, 26, 70, 17, 60, 1.0],
  [1426210, 0, 15, 370, 14, 21, 0], [383870, 0, 5, 800, 4, 9, 0], [870780, 1, 17, 260, 11, 28, 46.5],
  [1850570, 0, 0, 0, 41, 114, 0], [1057090, 1, 20, 300, 12, 21, 11.9], [1237970, 1, 31, 150, 6, 22, 71.0],
  [1551360, 1, 58, 33, 20, 140, 134.0], [289070, 1, 245, 55, 22, 440, 18.2], [255710, 0, 83, 530, 40, 230, 0],
  [2358720, 1, 40, 28, 39, 66, 128.1], [1903340, 1, 47, 11, 29, 68, 41.8], [1623730, 0, 19, 330, 47, 180, 0],
  [400, 1, 6, 640, 3, 10, 4.3], [1817070, 1, 23, 47, 17, 35, 65.5], [2246340, 0, 0, 0, 16, 90, 0],
  [2623190, 1, 11, 16, 27, 63, 106.8], [2677660, 1, 18, 38, 17, 34, 119.9], [1190970, 0, 8, 460, 6, 13, 0],
];

const consoles = {
  "playstation xbox switch": [
    1091500, 1145360, 367520, 1030300, 292030, 413150, 620, 632470, 504230, 268910, 588650, 1868140, 782330, 105600, 264710,
    275850, 753640, 524220, 1687950, 646570, 2379780, 1794680, 1092790, 1426210, 383870, 870780, 289070, 255710, 400,
  ],
  "playstation xbox": [
    1245620, 1086940, 1174180, 220, 548430, 526870, 814380, 374320, 582010, 2050650, 553850, 1850570, 1237970, 1551360, 2358720,
    1903340, 1623730, 2246340, 2623190, 2677660, 1190970,
  ],
  "xbox switch": [1057090],
  playstation: [1593500, 2322010, 2215430, 1817070],
  xbox: [892970],
  switch: [427520],
};

const riot = [
  ["LeagueOfLegends", "league", "League of Legends", 890, 3, 24.6, "Oct 27, 2009", ["Action", "Strategy"]],
  ["Valorant", "valorant", "VALORANT", 154, 13, 41.2, "Jun 2, 2020", ["Action"]],
];

function stores(ids) {
  return new Promise((resolve, reject) => {
    const steam = spawn(path.join(root, "steam/out/codec-steam.exe"));
    steam.on("error", reject);
    createInterface({ input: steam.stdout }).once("line", (line) => {
      steam.stdin.end();
      const answer = JSON.parse(line);
      if (answer.error) reject(new Error(answer.error));
      else resolve(answer.apps);
    });
    steam.stdin.write(JSON.stringify({ id: 1, op: "assets", apps: ids }) + "\n");
  });
}

async function save(url, file) {
  if (!url || existsSync(file)) return existsSync(file);
  const reply = await fetch(url);
  if (!reply.ok) return false;
  await writeFile(file, Buffer.from(await reply.arrayBuffer()));
  return true;
}

async function details(id) {
  const reply = await fetch(`https://store.steampowered.com/api/appdetails?appids=${id}&l=english&cc=us`);
  return reply.ok ? (await reply.json())?.[id]?.data : undefined;
}

const ago = (days) => (days ? new Date(Date.now() - days * 864e5).toISOString() : null);
const text = (html) =>
  html?.replace(/<[^>]+>/g, " ").replace(/&amp;/g, "&").replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/\s+/g, " ").trim();

const art = await stores(games.map((g) => g[0]));
const library = [];
const queue = games.map((game, index) => [game, index]);
await Promise.all(
  Array.from({ length: 8 }, async () => {
    for (let next = queue.shift(); next; next = queue.shift()) {
      const [[id, installed, hours, last, main, full, size], index] = next;
      const found = art[id];
      if (!found) continue;
      const folder = path.join(demo, String(id));
      await mkdir(folder, { recursive: true });
      const icon = found.icon?.endsWith(".ico") ? "icon.ico" : "icon.jpg";
      const [cover, hero, logo, small, info] = await Promise.all([
        save(found.cover, path.join(folder, "cover.jpg")),
        save(found.hero, path.join(folder, "hero.jpg")),
        save(found.logo, path.join(folder, "logo.png")),
        save(found.icon, path.join(folder, icon)),
        details(id),
      ]);
      library[index] = {
        id: String(id),
        name: found.name,
        source: "Steam",
        installed: !!installed,
        favourite: [1245620, 2379780, 1086940].includes(id),
        cover: cover ? `${id}/cover.jpg` : null,
        hero: hero ? `${id}/hero.jpg` : null,
        logo: logo ? `${id}/logo.png` : null,
        icon: small ? `${id}/${icon}` : null,
        publisher: info?.publishers?.join(", ") ?? null,
        developer: info?.developers?.join(", ") ?? null,
        genres: info?.genres?.slice(0, 4).map((g) => g.description) ?? [],
        released: info?.release_date?.date ?? null,
        price: info?.is_free ? "Free" : (info?.price_overview?.final_formatted ?? null),
        discount: info?.price_overview?.discount_percent ?? 0,
        fullPrice: info?.price_overview?.initial_formatted || null,
        description: text(info?.short_description) ?? null,
        achievements: info?.achievements?.total ?? 0,
        platforms: [
          ...Object.entries(info?.platforms ?? {}).filter(([, on]) => on).map(([name]) => name),
          ...Object.entries(consoles).filter(([, ids]) => ids.includes(id)).flatMap(([names]) => names.split(" ")),
        ],
        hours,
        lastPlayed: ago(last),
        mainStory: main,
        completionist: full,
        sizeGb: size,
        added: ago(1400 - index * 23),
      };
    }
  }),
);

// Riot's games are not on Steam; their art ships with the app.
const assets = path.join(root, "Codec.Avalonia/Assets");
await cp(path.join(assets, "Riot"), path.join(demo, "riot"), { recursive: true });
await cp(path.join(assets, "Platforms"), path.join(demo, "Platforms"), { recursive: true });
await cp(path.join(assets, "shrimpSleep.png"), path.join(demo, "shrimpSleep.png"));
for (const [folder, prefix, name, hours, last, size, released, genres] of riot) {
  const file = (kind) =>
    ["jpg", "png", "ico"].map((end) => `riot/${folder}/${prefix}${kind}.${end}`).find((f) => existsSync(path.join(demo, f))) ?? null;
  library.push({
    id: `riot-${folder}`, name, source: "Riot Games", installed: true, favourite: false,
    cover: file("Capsule"), hero: file("Hero"), logo: file("Logo"), icon: file("Icon"),
    publisher: "Riot Games", developer: "Riot Games", genres, released, price: "Free", discount: 0, fullPrice: null,
    description: null, achievements: 0, platforms: ["windows", "mac"], hours, lastPlayed: ago(last),
    mainStory: 0, completionist: 0, sizeGb: size, added: ago(500),
  });
}
const done = library.filter(Boolean);
await writeFile(path.join(demo, "library.json"), JSON.stringify(done, null, 1));
console.log(`${done.length} games, ${done.filter((g) => !g.hero || !g.logo || !g.cover).length} with missing art`);
