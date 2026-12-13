# Architecture

Codec is a C# application on .NET 9. The logic is C#, the UI is Avalonia, and Codec no longer uses WinUI. It is Windows-only, keeps its Windows integrations (Registry, DPAPI, launcher discovery, tray, file pickers), and Velopack handles install and updates. Why it is built this way is in `decisions.md`.

## C# core

The backend and logic are C#. Codec depends on SteamKit2 for its Steam features: it signs in with a stored token or a QR code, reads the account's owned library, and refreshes achievement progress (`Codec.Core/Services/Steam`).

If a different UI is ever added, it would be a sidecar process on top of this C# core.

## Avalonia UI

The UI is Avalonia 12.1, rendered through Skia and HarfBuzz, the same rasteriser and text shaper behind Chromium-based apps. Avalonia's Simple theme is only a neutral foundation: Codec owns the visible control styling, so there is no Fluent material, ripple, reveal or glow effect to design around. Avalonia also has a render-thread compositor with its own animation API, available when UI-thread animation is not enough.

## Data sources

Every kind of metadata or asset follows one quality ladder: Steam first; if Steam does not have it, IGDB; then RAWG; then SteamGridDB. SteamGridDB comes last because its content is fan uploads rather than official art, but it is a legitimate last step. For icons, a game's own local official files (its executable's icon, bundled launcher assets such as Riot's) rank directly after Steam. A new field or asset takes its source from this ladder.

## Layout

- `Codec.Core` is the C# logic and services: models, storage, scanning, launcher integrations, Steam, metadata and artwork, updates. It has no UI-framework types, and models and services stay independent of the UI framework.
- `Codec.Avalonia` is the UI and the executable: views, styles, view models, tray and window handling.
- `Codec.Tests` holds the tests.

## Rules

### Closing keeps the data

Closing keeps the data. A surface that fades out (Details, Game Settings, an overlay, Settings, a notice, the hidden-games list) is still on screen for its exit, so closing flips only its open flag and never clears or swaps what it shows; the last shown data stays until the next open replaces it, and a view model sets the new data before it sets the open flag. Logic that asks whether a surface is open reads the flag, never whether its data is null, and anything the surface runs (commands, hotkeys, trailers) stops on close while the data stays as a plain reference.

### App data paths

Every app data path resolves through `AppDataPaths.Root`, so there is one place that decides where Codec stores things.

### Performance and threading

- Images decode to the width they are drawn at, times render scaling, times 1.06 headroom for hover growth, and re-decode once a resize has settled for 150 ms. Layout always runs on the artwork's own size, so a smaller decode moves nothing.
- A recycled row or a new game drops the previous image at once (`ClearOnRebind`) rather than showing it until the next one decodes.
- The art tint samples the cover at 24x36, averages pixels with saturation above 0.22 and luminance between 45 and 225, and lifts anything darker than 90. It is decoded off the UI thread, cached by source, and stays a view concern.

## Verification

Tests never touch real app data: every path resolves through `AppDataPaths.Root`, which `Codec.Tests` redirects to a temp folder before any test runs, and which throws in a detected test host (xunit assemblies loaded) whenever no redirect is set, independent of the redirect being armed.

Runtime checks drive the real window without stealing focus. Capture with `PrintWindow` (`PW_RENDERFULLCONTENT`) from a per-monitor DPI-aware process, sizing the bitmap by `GetDpiForWindow`, or the right and bottom edges are silently lost. Measure pixels across frames taken at known offsets to prove motion. Posted clicks and keys work. A posted hover is cancelled by `WM_MOUSELEAVE` within a frame, and Ctrl must go through `SendInput` because Avalonia reads modifiers off the real keyboard. Hit-testing is checked by sending `WM_NCHITTEST`. Frame colour and corners need a real screen capture, because DWM composites them.

Measured runs start the published Release build (ReadyToRun) with `--data-dir <folder>`, which redirects `AppDataPaths.Root`, and `--perf-log <file>`, which writes how long the UI thread was blocked and the working set twice a second. `PerformanceTests` in `Codec.Tests` does this on a seeded temp library and drives the window with posted messages; they are `Explicit` and run locally with `Codec.Tests.exe -explicit only -trait Category=Performance`.
