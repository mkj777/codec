# Architecture

Sundown is a Windows app made of two programs. `sundown.exe` is written in Rust: it owns the window, draws the interface on the graphics card and keeps the library. `sundown-core.exe` is written in C# and compiled to native code: it finds games, fetches metadata and artwork and reads what Steam, Epic and Battle.net know, and it only runs while there is such work. The interface is TypeScript, HTML and CSS. Why it is built this way is in `decisions/` and, up to 2027-01-01, in `decisions.md`.

## Layout

- `ui/` is the interface: Preact (imported as `react`), Tailwind 4, zustand, Lucide. Vite builds it to one script and one stylesheet.
- `shell/` runs that interface in a native window without a browser. It knows nothing about games.
- `app/` is the executable: library, settings, launching games, tray, and the link to the core program.
- `core/` is the core program, a thin host around `Codec.Core`.
- `Codec.Core/` is the C# logic: scanning, launcher integrations, Steam, metadata and artwork, updates. It has no UI-framework types.
- `Codec.Tests/` holds the C# tests. It compiles the sources of `core/` too, all but `Program.cs`. The Rust tests stand below the code they test.
- `vendor/` holds two Blitz packages with fixes that are not released yet, among them that a picture or video can be clicked like any other element, `:focus-visible`, Enter and Space on a focused button, and `inert`.
- `Codec.Avalonia/` is the interface this one replaces. It leaves the repository when the native app is released.

## The window

- Blitz computes style and layout (Stylo from Firefox, Taffy, Parley). `shell/src/render.rs` draws the result with Direct2D and DirectWrite on a Direct3D 11 swap chain.
- `shell/src/script.rs` runs the interface in QuickJS, and `dom.js` gives it the part of the browser's DOM that Preact needs.
- A frame is only drawn when something changed. At rest the app uses no processor time.
- Pictures are decoded on short-lived threads at the size they are shown and live only on the graphics card. A smaller copy goes to `Pictures/` in the data folder, so the next start does not decode the original again.
- Videos are decoded by Windows on the graphics card and drawn like a picture.
- The window has an icon in the notification area from when it is made until Sundown ends, also while it is open.
- Closing to the tray removes the interface and hands its memory back; opening builds it again from the kept state.
- When the graphics driver is updated or crashes, the renderer opens a new device and the pictures are loaded again.
- A control shows its `data-tip` when the pointer rests on it.
- Long lists only contain the rows near the viewport (`useWindowed`). They look at the scroll position once per frame, a row that comes into view takes over the elements of one that left, and what a cover only shows under the pointer is added once scrolling rests.
- `shell/src/glide.rs` is how the mouse wheel feels. It follows the scroller and not the element under the pointer, which leaves a long list while it scrolls.
- The window's thread never waits for the disk, and holds no lock that somebody else keeps while they wait for it. Whatever still keeps the window from answering for 0.4 seconds is noted in `crash.log` with the piece of work that took so long (`shell/src/watch.rs`).

What the engine does not do: `backdrop-filter`, `mix-blend-mode`, conic gradients, `drop-shadow` filters, colour emoji. `user-select` has to be set on every element. An absolutely positioned child needs a positioned parent, or it lies above its siblings. An element with `position: fixed` takes the pointer from everything else, whatever its `z-index`.

A reset runs in the same process and window. The work of the core ends, the data is deleted and `Data::start_over` reads library and settings again from the empty folder. The interface lets the library leave meanwhile and then asks to `start-over`, which builds a new page that knows nothing of the old one.

## The core program

- Both sides speak JSON, one object per line, over standard input and output. Commands carry `do`, reports carry `on`. The list of both is in `core/Session.cs` and `ui/src/native.ts`.
- Only `sundown.exe` writes `library.json` and `settings.json`. The core reads them when it starts and reports what changed; what the player changes meanwhile is sent to it as `patch`. When it cannot read them, it does not begin.
- The library stays on disk. `sundown.exe` keeps the few fields the shelf needs and where in the file each game lies, and reads the full record when a game is opened. When another program has written the file since, it looks for the places again.
- One data folder has one Sundown: the first start takes a named mutex and keeps it until the process ends, a later one brings the first to the front (`shell::claim`).
- `Pace` decides how much of the PC the core may take. Work somebody waits for runs at full speed, just below normal priority. Work nobody waits for (`maintain` and the details that follow a quiet scan) runs at idle priority, in Windows' efficiency mode and last in line for the disk. A click on Scan in the middle of it brings the core back to full speed at once.
- The core ends two seconds after its last piece of work, or as soon as Sundown closes. It says `rest`, the app saves and answers `saved`; a command that crossed that `rest` comes back as `again` and goes to the next process. When the core crashes or cannot start, the interface hears `idle` and stops showing its work as running, and the next command starts it again.
- `Core::stop` is final: whatever the process still says after it is ignored, so whoever takes over the data folder is the only one to write it.
- It is compiled ahead of time, so JSON goes through the generated contexts in `CodecJson` and COM through generated interfaces. Reflection-based serialization fails there.
- Its heap is limited to 384 MB, which keeps artwork buffers from piling up during a scan.
- Its thread pool starts with 64 threads. Much of the work waits for the disk, and that must not hold up what waits for the network.

## Finding games

A scan is a chain in which no game waits for another:

1. All launchers are asked at once (`GameScanner`). Then `HeuristicScanner` walks the folders none of them answers for. `FolderListing` reads each folder from the disk once, whoever asks.
2. Every candidate is checked on its own (`ValidateCandidateAsync`): IGDB is asked for the name while the start file is still being looked for.
3. `GameImportPipeline.IdentifyAsync` finds out which game it is and gets its cover. That is all it takes to stand on the shelf.
4. `CompleteAsync` loads everything else, for all new games together. `details` tells the interface for which games it is still running. A game whose details did not arrive, because the app was closed or offline, gets them at the next start.

When the search is over, the launchers' own lists add the games that are not installed. New ones get their covers first, all at once, and their details afterwards (`BringInAsync`). A search the player waits for only ends when those covers are there (`ScanEnd`).

A search brings thousands of messages about games. The interface collects them for a tenth of a second and works them off together (`collect` in `store.ts`), in a library of thousands for longer, and any other message at once. The library behind the greeting of a first start rests until it is opened.

`ScanCache` remembers every check that came to an end: a game with what it was recognised by, and for a day also a folder no database knows. The next scan asks the network only about folders that changed since. A check whose lookup failed is not remembered.

While the greeting of a first start is on screen, the interface sends `prepare`: the core opens its connections, so Begin starts with the search itself. `SteamServers` finds the nearest Steam server by knocking at one server of every data centre.

## Following Steam

`app/src/steam.rs` lets Windows report writes in the `steamapps` folder of every Steam library and sleeps until then, so it costs nothing while Steam rests. It waits a second for Steam to finish writing and compares which games have a manifest whose `StateFlags` say that every file is there. Only when that differs does it send `installs`, and the core checks the Steam games as it does after every start. Which games are on their way goes straight to the interface as `installing` and is never stored. Steam's own count of the bytes stays at 0 until the end, so `download.rs` adds up the chunks that Steam lists beside the download (`downloading/state_<app>_<depot>.patch`) with the sizes from its depot manifests (`depotcache`). The gigabytes count what is loaded, the share what lies unpacked in the files, as in Steam. Both formats are undocumented: when one changes, only the numbers are missing. It looks every few seconds while a download moves, and less and less often while it waits. A library that is missing keeps what was last seen of it and is looked for once a minute.

Steam comes to the front to ask where to install a game. It writes the manifest once that is answered, which is the sign for `focus.rs` to bring Sundown back and close Steam's window, but only for a game Sundown asked for and only while Steam still is in front. After an uninstall the sign is the core's word that the game is gone. Epic's window is minimized instead of closed, since nothing says that the launcher keeps running without it. Battle.net's is closed, or minimized when its `HideOnClose` setting says that closing quits it.

Which games the account may play stands in Steam's own files as well (`SteamLocalLibrary`), so there is no sign-in:

- The registry (`ActiveUser`, else `AutoLoginUser`) and `config/loginusers.vdf` name the account.
- `userdata/<account>/config/licensecache` lists its licences. One that is borrowed names the owner in the family. The file is hidden behind a stream of numbers that begins with the account id, and a checksum tells whether it was read right.
- `appcache/packageinfo.vdf` says which apps are in a package, and `appcache/appinfo/` or the older `appcache/appinfo.vdf` which of them are games.
- `appcache/stats/` and `userdata/<account>/config/localconfig.vdf` tell achievements and last sessions.

`SteamLibrary` notes on every entry whether the game is owned or from the family. It only takes such a note back when Steam knows every package and that app; some apps stay unknown for ever, so one of them must not hold up the rest. An entry is never deleted, the interface leaves out what nobody here can play, so an account that comes back finds its favourites. The watcher looks at the same folders and sends `installs` when a licence or the account changes, and again when Steam has looked up what a new licence contains. Steam's `config.vdf` and `local.vdf`, where it keeps its tokens, are never opened, and the access tokens inside the licences are skipped.

The variable `CODEC_STEAM` names another folder as Steam's, with a `registry.vdf` in place of the registry, which is how `scripts/steam.mjs` stands in for it.

## Following Epic

Every launcher has a watcher of its own, which reports `installing` and `installs` under its own name and never touches what another one said. A game is named by its launcher and the id it has there. A new launcher adds itself to `Launcher` (`install.rs`), `FOLLOWED` (`main.rs`), the launchers in `Session.cs` and those in `shelf.ts`.

`epic.rs` follows the new Epic Games Launcher, whose folder stands in the registry (`HKCU\Software\Epic Games\EpicGamesLauncher`, `AppDataPath`). `EpicLauncherFiles` reads the same files in the core:

- `installations.jsonl` logs what is installed. The last line of an installation counts, and the file is always read whole because the launcher also writes it anew. With a line or a file that cannot be read, no game counts as removed.
- `cache/prod/catalog-cache.json` tells games from add-ons, engines and mod kits.
- `cache/prod/account/<account>/library-cache.json` lists the owned games. The account written last counts.
- `download/queue.json` names the running installs and their folders, but not how far they are. So the watcher adds up the files in that folder, every two seconds and less often for a game with many files, and only while a first install is active.

None of this is documented by Epic. When a format changes, games keep their last state. The `auth` folder, tokens and the sealed parts of these files are not read. The old launcher's manifests in `ProgramData` still count; its games can be found and started, but not installed or uninstalled from Sundown.

After every change `installs` runs `EpicLibrary`: entries get their ids and folder from Epic, what the folder search had found becomes Epic's, and the rest is added. An Epic game that is only owned never counts as a copy of another game, neither for a scan nor for Steam's games.

The variable `CODEC_EPIC` names another folder as the launcher's, also for the old manifests, which then lie in its `Manifests`. `scripts/epic.mjs` builds one.

## Following Battle.net

Battle.net is told what to do by starting its programs with arguments (`Order::Program` in `launch.rs`), not through an address. `battlenet.rs` knows them, `BattleNetFiles` reads the same list in the core:

- `Agent/product.db` in `ProgramData\Battle.net` is a protobuf list of what is installed or on its way: id, folder, region, edition, state. Editions that share a folder are games of their own. A list that is cut off changes nothing.
- `Cache` beside it holds the catalog as JSON. The newest index names its parts, and those give the English name and the start name of an id. English stands under `default`, and the main edition of World of Warcraft leaves its id to the game above it. What the catalog does not know, such as the app and its service, is no game. Without a catalog only games the library already has are followed.
- `Battle.net.config` in `AppData` is read for `HideOnClose` and nothing else, since it also holds account names. It is never written.

A start is `--exec="launch <start name>"`. Editions that share a start name are chosen with `launch_uid` first, and a game without a start name only has its page opened. An install is `--install --game=<id>` with the region of an installed game, an uninstall is `Blizzard Uninstaller.exe`. While Battle.net opens it hears nothing, so a start is repeated until a program runs from the game's folder, and an install once. After a start the window is put away without touching the front, which belongs to the game.

The list is not written while a game loads and names its size only once the download was paused. So the watcher adds up the files as for Epic, and `total` stays 0 until the size is known. The interface then shows gigabytes instead of a share. Nothing is measured unless a first install is active and Battle.net runs.

None of this is documented by Blizzard. Its logs, its local service and its tokens are not used. `BattleNetLibrary` takes games over as `EpicLibrary` does.

The variable `CODEC_BATTLENET` names another folder as Battle.net's. `scripts/battlenet.mjs` builds one.

## Starting with Windows

`sundown.exe --background` is what Windows runs when the player switched this on. It shows the icon in the tray and nothing else (`shell/src/tray.rs`): no window, no graphics device, no library, 2.5 MB of memory. Opening Sundown goes on with the normal start in the same process.

Meanwhile `calm.rs` waits until the processor had little to do for ten seconds and no game fills the screen. Then the core does once what it does after every start, at its quiet pace.

The entry lies in the registry (`autostart.rs`) and only there, since the Task Manager can switch it off as well. The interface sees it as the setting `StartWithWindows`, which never reaches `settings.json`. A folder given with `--data-dir` gets an entry of its own. Reset and uninstalling remove it.

## Data sources

Every kind of metadata or asset follows one quality ladder: Steam first; if Steam does not have it, IGDB; then RAWG; then SteamGridDB. SteamGridDB comes last because its content is fan uploads rather than official art, but it is a legitimate last step. For icons, official art from Sundown's server and then the icon of the game's own executable rank directly after Steam. A new field or asset takes its source from this ladder.

IGDB allows four requests within any second, and all players share them. `IgdbClient` therefore asks with as few as it can: the same question about many games goes out as one question, and up to ten different ones travel in one request. A search cannot be packed, so a game is looked up by its exact title first and only searched for when no game bears it.

IGDB, RAWG and SteamGridDB want a key, and an app that everybody can open cannot keep one. So Sundown asks them, and HowLongToBeat as well, through a server of its own (`CodecServer`): `https://api.codeclibrary.dev`, built from [codec-api-proxy](https://github.com/mkj777/codec-api-proxy). It remembers answers, so what another player asked lately costs nobody a request. It also keeps to the limits that all players share: four questions a second at IGDB, 60 a minute at HowLongToBeat. A play time that does not fit in answers 503, and the server asks for it later by itself. A question to IGDB waits for ten seconds at most, and when 40 are waiting already the next one gets its 503 at once. The variable `CODEC_API` names another server, a local one for example.

It is a single server, so Sundown has to get along without it. When nobody answers there, its questions fail at once for the next ten seconds (`SilentServer`), or a search would wait at every step. A player who starts a search ends that pause. Steam's games never ask it before they are on the shelf, for the others Steam's own search takes over. A game whose details were loaded while the server was silent, or while it or a database behind it was too busy, is marked (`Game.LacksDetails`), and the next search or the next start loads them again. If IGDB could not say which game it is, that question is asked again first.

The player does not have to do any of that. The core then adds to its `rest` what it wants to be told `later`, and the app sends it `catch-up` after 30 seconds, after another two minutes and after another five, for as long as something is still open. In between no core is running. A running game is left in peace, and any other command starts the three pauses over.

Steam is asked about many games at once: name, cover, description, screenshots, ratings, price and reviews 50 at a time (`SteamStoreService`), the addresses of hero, logo and icon up to 100 at a time over the anonymous connection (`CollectedLookup` in `SteamKitService`), because Steam leaves many single questions at the same time unanswered. So 5000 games take about 150 questions. Only for an installed game, and for one the store does not describe there, Sundown asks for the store page of that game alone. The store shuts out a PC that does so more than about 200 times in five minutes; `StoreBudget` keeps Sundown below that and leaves the store alone for a while after a refusal. Pictures do not depend on the description. A game that is left with gaps is marked with `LacksDetails` and comes back with the next `catch-up`.

Covers and details are loaded in the order of the rail: installed games first, then what was played last (`Session.RankOf`, `Turns`).

It also has the official art that no database has right: Riot's games and Fortnite's logo. `OfficialArtService` reads the list of it once a day and downloads the pictures of the games that are here; their addresses change with the pictures. Only games without a Steam id look there. A Battle.net game without one takes cover, logo and icon from Battle.net's own cache instead (`BattleNetArtService`); its backgrounds are nearly black, so the hero comes from the ladder. A game of Epic's launcher that has no Steam id and is not on the server's list takes cover, hero and logo from Epic's catalog (`EpicArtService`), which the old and the new launcher keep on the disk; the pictures are loaded from Epic in the size they are shown. Art that is taller than wide fills a cover, wide art stays whole.

Prices and reviews come from Steam's store API (`SteamStoreService`), which answers for fifty games at a time. They are brought up to date once a day.

## The website

`website/` is the page at sundown.maximiliankielholz.de: Vite, React, Base UI and Tailwind, its design tokens in `src/index.css`. The build renders the page once to HTML (`scripts/prerender.mjs`), so search engines read it without JavaScript; the browser takes it over from there.

The code is split by topic, not by kind: `sunset` (the opening), `replay` (the search one can run), `product` (what the app does, questions), `distribution` (release and download) and `seo` (title, description, structured data). Each keeps its facts and rules in `domain`, which imports no library, and shows them in `ui`; `infrastructure` is for what talks to the outside; so far no topic needs it. `shared/ui` has what several of them use. `tests/unit/architecture.test.ts` guards this.

The valley of the opening is three pictures in `public/hero`: the whole view, its foreground cut out, and the foreground by night. The name stands between the view and the foreground, so it sinks behind the mountains; scrolling only moves the letters and fades the pictures. After a release, the version, size and installer name in `distribution/domain/release.ts` change. The same state is written out by hand in `public/llms.txt`, in the labels in `replay/domain/search-replay.ts` and in the download test in `tests/e2e/visitor.spec.ts`, which change with it. `node scripts/pictures.mjs` takes the preview picture and the icon anew from the built page.

`scripts/check.sh website` runs the types, the unit tests, the browser tests with Playwright and Lighthouse, all headless.

## Rules

### Closing keeps the data

A surface that fades out (Details, Game Settings, an overlay, Options, a notice) is still on screen for its exit. `Reveal` keeps its children until it has left, and the surface keeps showing the last data until the next open replaces it.

### App data paths

`--data-dir <folder>` decides where Sundown stores things; without it that is `%LOCALAPPDATA%\Sundown Library`, or `Codec Game Library` where a version before 0.10.0 made one: the library names its pictures by full path, so that folder is not moved. A file is written next to the old one and swapped in, with the previous version kept as `.bak`. That happens in the background; when another program holds the file, Sundown tries again for a while. A library that is damaged is set aside, never deleted; one that another program holds is waited for half a second and otherwise left alone. Problems and crashes of both programs are written to `crash.log`.

## Releases

- A tag `v1.2.3` on `master` starts `.github/workflows/release.yml`. The version comes from the tag alone; the project files stay at 0.0.0. When Sundown's server does not answer, the release stops right there.
- `package.yml` builds the package with `scripts/package.ps1` and tries it out with `scripts/try-package.ps1` on a runner: the published version updates to it, it starts, it updates itself, it is installed from scratch, waits in the tray and is removed. A pull request that changes the packaging runs the same once it is ready for review.
- Then the release waits for the CI of that commit, publishes all files at once and checks that the latest release serves the new version. Every installed Sundown and the download button of the website read from there, so the name `Sundown-win-Setup.exe`, the package id `Codec` and the channel `win` must stay. The id is the one place where the old name lives on: with a new one, the installer would put a second app beside an installed 0.8.0, and removing that one deletes the library of both.
- To take a release back, turn it into a draft on GitHub.
- `vpk` is pinned in `.config/dotnet-tools.json` to the version of the Velopack package in `Codec.Core`.

## Verification

`scripts/check.sh` builds and tests everything. CI (`ci.yml`) runs it for every pull request that is ready for review (not for drafts) and for `master`, the interface and the app beside the core. Tests never touch real app data: every C# path resolves through `AppDataPaths.Root`, which `Codec.Tests` redirects to a temp folder and which throws in a test host without a redirect. Every story in `prd.md` needs a test: a C# test names it as `Trait("Story", "US-050")`, a Rust test in its own name, `us_084_…`.

`scripts/drive.ps1` uses the running app like a player and saves pictures of the window; `.claude/skills/verify` explains it. It runs Sundown on a desktop of its own that no screen shows and posts messages to the window, so it takes neither the pointer nor the focus from whoever works at the PC, and it works while the PC is locked. It moves the pointer the way Windows does: it asks the window what lies there first. With `CODEC_SYNTHETIC_INPUT` set, Play reports what it would start instead of starting it, and with `CODEC_QUIET` no background work starts by itself.
