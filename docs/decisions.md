# Decisions

One line per decision: `YYYY-MM-DD: decision — short reason`. Oldest first.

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
- 2026-12-13: The QA report's seven FAILs (build v0.9.0) became PRD criteria tagged by QA ID, with US-124 for keyboard use. A Steam game no longer needs to appear in `libraryfolders.vdf` to count as installed, because Steam writes that list late; the manifest and a populated install folder decide.
- 2026-12-13: Questions in Settings (Reset, Disconnect) open beside the surface as an overlay card, so no row moves; Settings is tested by clicking every control in a headless Avalonia session on the real window, never by moving the user's pointer.
- 2026-12-13: Settings is renamed Options; Add and Scan moved there from the rail, which now ends with Options; a top section selector (Library, Steam, App) replaces the single list, per-row icons are dropped, and the surface height follows the window while text keeps its size.
