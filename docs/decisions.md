# Decisions

Closed archive of the decisions up to 2027-01-01, oldest first. Newer ones are one file each in [decisions/](decisions/).

2026-08-11: Replace WinUI with Avalonia — more freedom than WinUI, so the app can sit closer to the modern desktop stack (Electron, Tauri) in look and feel.
2026-09-07: Codec stays opaque, no Mica — at a tint that keeps the palette it is invisible, at one where it reads it turns the rail and caption neutral grey.
2026-11-11: Data sources follow one ladder: Steam, IGDB, RAWG, SteamGridDB — ranked by quality; SteamGridDB last because it is fan uploads.
2026-12-04: Keep the core in C# — Codec depends on SteamKit2 for sign-in, the owned library and achievements.
2026-12-04: Any other UI could only be a sidecar process on the C# core — the core stays C#.
2026-12-04: No Electron or Tauri — Avalonia renders through the same Skia and HarfBuzz stack, and a Codec build measured 370 MB working set against 1188 MB for the Electron-based Claude desktop.
2026-12-04: Icons come only from Lucide, outline, one 1.75 stroke; brand marks come from Simple Icons — one consistent icon language, no Unicode symbols or emoji.
2026-12-04: Design docs hold rules, not documented one-off exceptions — outliers get fixed or reported.
2026-12-04: Closing a surface only flips its open flag, data stays until the next open — the surface is still on screen during its exit animation.
2026-12-04: Tests never touch real app data, all paths go through AppDataPaths — a test run must not be able to damage a player's library.
2026-12-04: The scan notice shows Added and Processing counts as Lucide icon-and-number pairs — a live tally with less text.
2026-12-04: Library tabs are All, Installed and Recent, with a one-line count — no "not installed only" view, no two-line installed and storage summary.
2026-12-04: No full-screen scan overlay, first-run progress lives in onboarding and later scans in a notice — progress is shown without blocking the library.
2026-12-04: Drop the superpowers spec and plan workflow — the retired specs were folded into the design doc.
2026-12-05: Designs are colour-only token files (Codec, Classic) switched live from a Settings dropdown — Classic brings back the neutral grey of the first mockup without touching layout.
2026-12-05: The favourite ribbon is gone from library covers — covers stay clean; the rail still marks favourites with a star.
2026-12-05: Developer builds close the window outright, with no tray and no close-behaviour question.
2026-12-05: View, sort and source moved from the library into one filter popup beside the rail search, and the count moved to the foot of the shelf — the shelf is only covers.
2026-12-06: Settings carries version and a GitHub icon on one foot line (the footer link is gone), is taller, and its close button is centred on the title; onboarding shows the window buttons.
2026-12-06: Recent shows only games that have a last-played time, no longer falling back to the date added, and says "No recents." when empty.
2026-12-12: The PRD (docs/prd.md) records the current feature set as user stories with a status each, and is the checklist for finishing the Avalonia migration — the consolidation of 2026-12-05 had left the product requirements without a home.
2026-12-12: Favouriting is right-click only, through Codec's own context menu on covers and rail rows — the shelf stays clean without the ribbon, and the menu has room for more actions later.
2026-12-12: An empty Installed view says "None installed! Wow, do you even need me?" — the same empty look as Recent, with Codec's voice.
2026-12-12: The startup and rail-hover stutter is put down to the Visual Studio debugger and set aside.
2026-12-12: The README follows the structure in CLAUDE.md: one sentence, screenshot, features, installation, development, build, thanks.
2026-12-12: Every PRD story has tests tagged `Story` with its id (`dotnet test --filter Story=US-014`), written before the migration is finished; a failing test marks a story the code does not meet yet, and runtime-only criteria are `Explicit` tests.
2026-12-12: Performance stories are measured by `--perf-log` runs of the published ReadyToRun build in explicit local tests, not in CI; the logic seams are `IProcessLauncher` and `MetadataLadder`.
2026-12-13: The QA report's seven FAILs (build v0.9.0) became PRD criteria tagged by QA ID, with US-124 for keyboard use. A Steam game no longer needs to appear in `libraryfolders.vdf` to count as installed, because Steam writes that list late; the manifest and a populated install folder decide.
2026-12-13: Questions in Settings (Reset, Disconnect) open beside the surface as an overlay card, so no row moves; Settings is tested by clicking every control in a headless Avalonia session on the real window, never by moving the user's pointer.
2026-12-13: Settings is renamed Options; Add and Scan moved there from the rail, which now ends with Options; a top section selector (Library, Steam, App) replaces the single list, per-row icons are dropped, and the surface height follows the window while text keeps its size.
2026-12-24: Rebuild the app shell in Rust with its own Direct2D renderer; this replaces Avalonia (2026-08-11) — far less memory and a faster start, and AXAML never became pleasant to work with.
2026-12-24: The interface is TypeScript, HTML and CSS on Blitz, without a browser — the freedom and the libraries of web design without a second browser in memory.
2026-12-24: The C# core stays, compiled to native code, as a separate program that only runs while there is work; this replaces "the core stays C#" as the host of the UI (2026-12-04) — SteamKit2 needs C#, the tested logic stays valid, and at rest it costs nothing.
2026-12-24: No scanner in Rust — the local search already takes 0.15 s; the time of a scan is spent waiting for IGDB's four requests a second.
2026-12-24: SteamKit2 4.0 beta instead of 3.4 — only version 4 can be compiled to native code.
2026-12-24: Trailers play through Windows' own media player — it decodes on the graphics card and makes the 283 MB of LibVLC unnecessary.
2026-12-24: The start no longer fetches three Steam addresses per game in advance — nothing read the results.
2026-12-24: Prices and reviews come from Steam's store API instead of SteamSpy and the review address — the review address now leads to the store's home page, so no game had reviews, and one request answers for fifty games.
2026-12-24: IGDB is asked for the exact title before it is searched — a title query shares its request with nine others, a search does not.
2026-12-24: Closing Options while the Steam code is waiting cancels the sign-in — nobody can scan a code that is gone, and the work process would keep running for it.
2026-12-24: A Steam sync fetches details and covers first, shows games as they are ready and reads achievements last — Steam answers one achievement request every 1.5 seconds, so a first sync showed nothing new for minutes.
2026-12-24: Classic is the default design and the one everything is checked in; Codec stays as the second choice.
2026-12-24: Options is rebuilt as the app in small, a rail of pages beside the page, and sets the pattern for every pop-up; this replaces the tabs on top (2026-12-13) — the rows had no common edge and nothing showed which of them did something.
2026-12-24: Every question is one centred card; this replaces the card beside the surface (2026-12-13) — one way of asking, and it fits every window. Game Settings keeps its own on the panel.
2026-12-24: Game Settings stays a panel on the game's art, as in Avalonia, not a drawer over the whole height.
2026-12-24: A found game goes onto the shelf with its name and cover, and its details follow — waiting for both kept the 40 games of a first scan away for 10 s instead of 1.3 s.
2026-12-24: Codec chooses the Steam server itself, the first one to answer — a new client is sent to servers anywhere in the world, and a far one cost up to 5 s.
2026-12-24: The first scan is prepared while the greeting is on screen — opening the connections took up to 0.9 s after the click on Begin.
2026-12-24: Releases come from a tag `v1.2.3` on `master` and are built and tried out by GitHub Actions — nobody has to build on their own PC, and what players get was installed, updated and removed once before.
2026-12-24: Reviews of pull requests come from `mkj777/claude-review`; only the small file that starts them lies here.
2026-12-24: The speed of a search goes before the memory it takes — it is over in seconds. More memory than it has now did not make it faster, so the limits stay.
2026-12-24: A search remembers every finished check, for a day also the folders no database knows, and no longer asks Steam again about games it knows — repeating a search takes 0.1 s instead of 0.7 s.
2026-12-24: Work nobody waits for runs at idle priority in Windows' efficiency mode, work the player asked for at full speed — the one must never be noticed, the other never be waited for.
2026-12-24: Codec can start with Windows as nothing but an icon in the tray, and searches once the PC is calm — 2.5 MB and no processor time leave nothing to weigh up. It is off until the player switches it on, because the start of Windows is theirs.
2026-12-24: One data folder has one Codec, held by a named mutex from the first moment to the last — looking for the other's window left a gap, and six quick starts gave six Codecs that wrote over each other.
2026-12-24: A reset ends the running work first, deletes the library last and stops at the first file it cannot delete — Codec can then go on with the library it had.
2026-12-24: A file that another program holds is not a damaged one: it is waited for, and otherwise neither set aside, nor written over, nor replaced by its backup.
2026-12-24: A question covers the notices too — Tab went from the question into a notice behind it.
2026-12-24: The brand is Shrimp: he runs when you ask and sleeps when you don't, and his orange is the only colour beside grey — speed and calm are what the third build is for, and he had been asleep in the sidebar since January.
2026-12-24: The README sells Codec as the fastest and calmest game library and tells how it got there; this replaces the structure from CLAUDE.md (2026-12-12) — three builds in fifteen months explain Codec better than a list of features.
2026-12-25: The art of Riot's games and Fortnite's logo comes from Codec's server and no longer with the installer — everybody downloaded 5 MB for games that few have, and a better picture had to wait for a release.
2026-12-25: The databases are asked through a server of our own, written in Rust, instead of functions at Vercel — it remembers for everybody what one player asked, keeps to what each database allows, and gets by with 10 MB of memory.
2026-12-25: A server that cannot be reached is left alone for ten seconds — on this day it was gone for ten minutes, and a first search then took over a minute instead of 19 seconds, waiting for it again at every step. What such a search could not learn is loaded later, or those games would never have had a description or a play time.
2026-12-25: A background from IGDB has to be key art or artwork and landscape comes first — every fifth picture there is a logo, a cover or an icon, and Fortnite stood in front of its own logo.
2026-12-25: The native app is released as 0.10.0; 0.9.0 stays the name of the Avalonia build, which was never released — the QA report and the build itself already carry that number.
2026-12-25: Steam's stand-in for a missing library cover, the wide picture on a blurred backdrop, does not count as a cover — the design letterboxes wide pictures, and a first search showed the stand-in until the refresh a week later replaced it.
2026-12-25: A refresh asks for the size and date of a picture before it loads it — a library of 325 games loaded 315 MB every week, 312 of them pictures it already had; Steam's servers ignore If-Modified-Since, so the question is a HEAD request.
2026-12-26: A game added by hand is looked up by its folder before its program — GoW.exe was turned away as no game, and Resident Evil 2 stood in the library as re2.
2026-12-26: "Too many questions" counts as no answer, whoever says it, and Codec asks again by itself after 30 seconds, two minutes and five minutes — in a test with a busy IGDB five games stayed without a description for good, and nobody would have known that a second search helps.
2026-12-26: The server turns a question to IGDB away at once when 40 are waiting — a first search that waited ten seconds for every no took 137 seconds, with an immediate no it takes 14 and the rest follows by itself.
2026-12-26: The mouse wheel has weight: a notch goes half a row and rolls out in 0.7 seconds, quick notches reach further — before, a notch jumped 300 pixels in a tenth of a second, and the rest of a movement was lost whenever another cover came under the pointer.
2026-12-26: Nothing that waits for the disk runs on the window's thread, and a file that another program holds is written later — the click on "Open library" saved the settings on the spot, so a busy disk or a virus scanner froze the window, and what could not be saved then was gone.
2026-12-27: The sidebar shows what was played, grouped by time, instead of naming all games a second time — somebody who plays the same game every day opens Codec to look back or to choose, not to start that game.
2026-12-27: Installed games that were never played stand first and larger, the shortest first, only for Steam — other launchers do not tell Codec what was played, and a wrong "Not played yet" is worse than none.
2026-12-27: View, sort and source filter became a few choices inside the search — they are needed now and then, and the filter button stood there always. Descending order and several sources at once are gone.
2026-12-27: No wordmark in the app; Classic gets a calm orange-red as its one accent and stays the default — the name in the corner stood in for a character the interface lacked.
2026-12-27: Window buttons are drawn by Codec and share a round plate with Options, replacing the rule to follow the platform's metrics — the shelf now begins at the top edge, and a strip only for three buttons was wasted.
2026-12-27: The sidebar can no longer be hidden, its width is dragged instead — it holds the search and the history, so an app without it lacks both, and how much room the names need differs from player to player.
2026-12-27: The sidebar lists every game, those without a session under "Never played" at the end — on the first start nothing was played yet, and the list stood empty.
2026-12-27: Window controls lie above dialogs — with Options open the window could be neither moved, minimized nor closed.
2026-12-27: Test sessions run on a desktop of their own — their windows showed up while somebody worked at the PC.
2026-12-27: Game Settings gets a wrench — the gear already stands for Options, and both are in view on the page of a game.
2026-12-27: The start shows its covers four across and two down instead of three by three — the mosaic stood taller than wide in a window that is wider than tall.
2026-12-27: Play rests on the dark plate of the window controls and fills with the accent only under the pointer — the large filled pill shouted over the art and vanished on orange art.
2026-12-27: Codec becomes Sundown — "Codec" sounds like video and audio codecs and is close to Codex. The website goes first, the app follows.
2026-12-27: The website moves into this repository, in `website/`, built anew with Vite, React, Base UI and Tailwind and split by topic (Domain-Driven Design) — one place for the app and what is said about it.
2026-12-27: The website is rendered to HTML at build time — the old page showed search engines 22 words and got no visitor from them.
2026-12-27: Phones draw the shelf of the website on half the screen and with a simpler material — it was not smooth there, and a frame now takes about a third of the time.
2026-12-27: CI and the package check run for a pull request only once it is ready for review, not while it is a draft — a draft is still being worked on, so its pushes need no run of their own.
2026-12-27: A painted valley replaces the three-dimensional shelf in the opening of the website, and three.js goes — it has more mood, works on every device and costs the PC nothing.
2026-12-27: The app is called Sundown everywhere a player looks, with the mark of the website as its icon; the package id and the internal names stay Codec — a new id would put a second app beside an installed 0.8.0, and removing that one deletes the library of both.
2026-12-27: Only new installations keep their data in `Sundown Library` — the library names its pictures by full path, and moving a folder that works is a risk without a gain.
2026-12-27: The design called Codec reads "Warm" in Options — it was the last place where the old name showed.
2026-12-28: Pictures whose file is gone come back first, before the startup search, and a named picture without its file counts as missing even when no source is noted — 0.8.0 kept the art of Riot games and the Fortnite logo in its program folder, and after the update they came back only at the end of all background work.
2026-12-28: The address of the website's preview picture carries a short hash of the picture — Discord and others keep a preview by its address and went on showing the old one.
2027-01-01: "Sundown" in a text is tinted peach in one place for every text, and the closing question answers "Keep open" or "Close" — with no wordmark in the app the colour is what makes the name recognisable, and the buttons need not repeat it.
2027-01-01: Danger is a muted red instead of pink, filled buttons and text in two steps of it — the pink Reset button stood out as too loud.
2027-01-01: Elements that show game data are marked `data-own` and keep "Sundown" untinted — matching texts against the library's titles missed games that are not in it, and publishers and descriptions.
2027-01-01: The context menu also starts or installs a game and opens its folder, and offers only what works for that game — they are what you look for on a right-click, and both already existed on the game page and in Game Settings.
2027-01-01: The tray icon is there whenever Sundown runs, also with the window open and with Close to tray off; Close to tray only decides what the close button does.
2027-01-01: A reset runs in the open window and builds the interface anew instead of restarting the program — the restart looked like a crash, and a new page leaves nothing of the old library behind.
2027-01-01: During a reset names and covers leave one by one and the sidebar slides out, then the greeting comes in; there is no sunset — one sees the library go, and the sun was more than the moment needs.
