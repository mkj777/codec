// Fills demo/ with a made-up library of well-known games, so the interface can be tried without a real account.
import { cp, mkdir, writeFile } from "node:fs/promises";
import { existsSync } from "node:fs";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const demo = path.join(root, "demo");

// app id, installed, hours played, days since the last session (0 = never), main story, completionist, size in GB
const games = [
  [1091500, 1, 86, 1, 26, 107, 70.2], [1245620, 1, 143, 2, 60, 134, 48.9], [1145360, 1, 64, 9, 23, 95, 12.4],
  [367520, 1, 41, 30, 27, 64, 7.6], [1030300, 1, 38, 4, 33, 58, 8.1], [1086940, 1, 112, 6, 68, 166, 122.7],
  [1174180, 1, 57, 44, 51, 187, 119.5], [292030, 0, 131, 390, 52, 174, 0], [413150, 1, 210, 3, 53, 160, 0.7],
  [620, 1, 19, 210, 9, 22, 12.1], [220, 0, 14, 900, 13, 21, 0], [1593500, 1, 28, 60, 21, 51, 66.3],
  [2322010, 1, 0, 0, 27, 56, 171.3], [2215430, 0, 12, 160, 25, 61, 0], [632470, 1, 33, 320, 23, 46, 11.3],
  [504230, 1, 16, 270, 8, 38, 1.2], [268910, 0, 9, 410, 11, 29, 0], [588650, 1, 47, 18, 15, 100, 3.8],
  [1868140, 1, 22, 12, 27, 63, 9.4], [548430, 1, 96, 8, 40, 260, 3.1], [782330, 0, 18, 510, 15, 27, 0],
  [427520, 1, 320, 5, 48, 130, 2.6], [526870, 1, 74, 25, 75, 180, 21.8], [105600, 1, 188, 90, 52, 203, 0.4],
  [892970, 0, 61, 240, 76, 190, 0], [264710, 1, 29, 130, 30, 56, 8.8], [275850, 0, 24, 620, 30, 140, 0],
  [753640, 1, 21, 350, 17, 28, 7.9], [814380, 1, 52, 75, 30, 70, 15.6], [374320, 0, 68, 700, 32, 101, 0],
  [582010, 0, 49, 480, 48, 380, 0], [524220, 1, 37, 190, 22, 62, 42.7], [1687950, 1, 0, 0, 100, 143, 36.4],
  [2050650, 1, 24, 21, 16, 66, 61.9], [646570, 1, 128, 10, 24, 180, 1.1], [2379780, 1, 92, 1, 31, 170, 0.3],
  [1794680, 1, 35, 95, 28, 102, 1.9], [1092790, 0, 13, 440, 12, 25, 0], [730, 1, 640, 7, 0, 0, 58.4],
  [570, 0, 210, 1200, 0, 0, 0], [553850, 1, 45, 14, 13, 126, 134.6], [1966720, 1, 26, 70, 17, 60, 1.0],
  [1426210, 0, 15, 370, 14, 21, 0], [383870, 1, 0, 0, 4, 9, 4.1], [870780, 1, 17, 260, 11, 28, 46.5],
  [1850570, 0, 0, 0, 41, 114, 0], [1057090, 1, 20, 300, 12, 21, 11.9], [1237970, 1, 31, 150, 6, 22, 71.0],
  [1551360, 1, 58, 33, 20, 140, 134.0], [289070, 1, 245, 55, 22, 440, 18.2], [255710, 0, 83, 530, 40, 230, 0],
  [2358720, 1, 40, 28, 39, 66, 128.1], [1903340, 1, 47, 11, 29, 68, 41.8], [1623730, 0, 19, 330, 47, 180, 0],
  [400, 1, 6, 640, 3, 10, 4.3], [1817070, 1, 23, 47, 17, 35, 65.5], [2246340, 1, 0, 0, 16, 90, 74.6],
  [2623190, 1, 11, 16, 27, 63, 106.8], [2677660, 1, 18, 38, 17, 34, 119.9], [1190970, 1, 0, 0, 6, 13, 9.3],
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
  ["League of Legends", 3, 24.6, "2009-10-27T00:00:00Z", ["Action", "Strategy"]],
  ["VALORANT", 13, 41.2, "2020-06-02T00:00:00Z", ["Action"]],
];

/** Names and artwork of many games at once, from the interface behind Steam's own store. */
async function stores(ids) {
  const ask = {
    ids: ids.map((appid) => ({ appid })),
    context: { language: "english", country_code: "US" },
    data_request: { include_assets: true },
  };
  const address = new URL("https://api.steampowered.com/IStoreBrowseService/GetItems/v1");
  address.searchParams.set("input_json", JSON.stringify(ask));
  const items = (await (await fetch(address)).json()).response.store_items;
  return Object.fromEntries(items.filter((item) => item.assets).map(({ appid, name, assets }) => {
    const host = "https://shared.akamai.steamstatic.com/store_item_assets";
    const url = (file) => file && `${host}/${assets.asset_url_format.replace("${FILENAME}", file)}`;
    // The interface does not name logos, but nearly every game has one at this address.
    const logo = `${host}/steam/apps/${appid}/logo.png`;
    const icon = assets.community_icon && `https://shared.akamai.steamstatic.com/community_assets/images/apps/${appid}/${assets.community_icon}.jpg`;
    return [appid, { name, cover: url(assets.library_capsule_2x), hero: url(assets.library_hero_2x ?? assets.library_hero), logo, icon }];
  }));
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

const guid = (id) => `00000000-0000-4000-8000-${String(id).padStart(12, "0")}`;
const day = (date) => (Date.parse(date) ? new Date(`${date} UTC`).toISOString() : null);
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
      const [cover, hero, logo, , info] = await Promise.all([
        save(found.cover, path.join(folder, "cover.jpg")),
        save(found.hero, path.join(folder, "hero.jpg")),
        save(found.logo, path.join(folder, "logo.png")),
        save(found.icon, path.join(folder, "icon.jpg")),
        details(id),
      ]);
      const price = info?.price_overview;
      library[index] = {
        Id: guid(id),
        Name: found.name,
        SteamID: id,
        ImportedFrom: "Steam",
        IsInstalled: !!installed,
        IsFullyImported: true,
        IsFavorite: [1245620, 2379780, 1086940].includes(id),
        LibCapsuleCache: cover ? `${id}/cover.jpg` : null,
        LibHeroCache: hero ? `${id}/hero.jpg` : null,
        LibLogoCache: logo ? `${id}/logo.png` : null,
        LibIconCache: ["icon.ico", "icon.jpg"].map((name) => `${id}/${name}`).find((file) => existsSync(path.join(demo, file))) ?? null,
        Publisher: info?.publishers?.join(", ") ?? null,
        Developer: info?.developers?.join(", ") ?? null,
        Genres: info?.genres?.slice(0, 4).map((g) => g.description) ?? [],
        ReleaseDate: day(info?.release_date?.date),
        Price: info?.is_free ? "Free" : (price?.final_formatted ?? null),
        PriceDiscount: price?.discount_percent ? `(${price.discount_percent}% off ${price.initial_formatted})` : null,
        Description: text(info?.short_description) ?? null,
        Media: [...(info?.screenshots ?? []).slice(0, 6).map((shot) => shot.path_full), ...(info?.movies ?? []).slice(0, 2).map((movie) => movie.hls_h264 ?? movie.dash_h264).filter(Boolean)],
        SteamAchievementsTotal: info?.achievements?.total ?? 0,
        SteamAchievementsUnlocked: Math.round((info?.achievements?.total ?? 0) * Math.min(0.94, hours / 110)),
        Platforms: [
          ...Object.entries(info?.platforms ?? {}).filter(([, on]) => on).map(([name]) => name),
          ...Object.entries(consoles).filter(([, ids]) => ids.includes(id)).flatMap(([names]) => names.split(" ")),
        ],
        SteamPageUrl: `https://store.steampowered.com/app/${id}`,
        OfficialWebsiteUrl: info?.website ?? null,
        LastPlayedUtc: ago(last),
        TimeToCompleteMainStory: main * 3600,
        TimeToCompleteCompletionist: full * 3600,
        FolderSize: Math.round(size * 1024 ** 3),
        DateAdded: ago(1400 - index * 23),
      };
    }
  }),
);

const assets = path.join(root, "Codec.Avalonia/Assets");
await cp(path.join(assets, "Platforms"), path.join(demo, "Platforms"), { recursive: true });
await cp(path.join(assets, "shrimpSleep.png"), path.join(demo, "shrimpSleep.png"));

// Riot's games are not on Steam; their art comes from Sundown's server.
const server = process.env.CODEC_API ?? "https://api.codeclibrary.dev";
const official = await fetch(new URL("/api/art", server))
  .then(async (answer) => (await answer.json()).games)
  .catch(() => []);
await mkdir(path.join(demo, "riot"), { recursive: true });
for (const [i, [name, last, size, released, genres]] of riot.entries()) {
  const art = official.find((game) => game.names.includes(name)) ?? {};
  const file = async (kind) => {
    if (!art[kind]) return null;
    const place = `riot/${name} ${path.basename(art[kind])}`;
    return (await save(new URL(art[kind], server), path.join(demo, place))) ? place : null;
  };
  library.push({
    Id: guid(i + 1), Name: name, ImportedFrom: "Riot Games", IsInstalled: true, IsFullyImported: true, IsFavorite: false,
    LibCapsuleCache: await file("cover"), LibHeroCache: await file("hero"), LibLogoCache: await file("logo"), LibIconCache: await file("icon"),
    Publisher: "Riot Games", Developer: "Riot Games", Genres: genres, ReleaseDate: released, Price: "Free",
    Platforms: ["windows", "mac"], LastPlayedUtc: ago(last), FolderSize: Math.round(size * 1024 ** 3), DateAdded: ago(500),
  });
}
const done = library.filter(Boolean);
await writeFile(path.join(demo, "library.json"), JSON.stringify(done, null, 1));
await writeFile(path.join(demo, "settings.json"), JSON.stringify({ OnboardingCompleted: true, CloseToTray: false, Theme: "Classic" }, null, 1));
console.log(`${done.length} games, ${done.filter((g) => !g.LibHeroCache || !g.LibLogoCache || !g.LibCapsuleCache).length} with missing art`);
