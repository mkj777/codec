# Tech Stack

Codec is a C# application on .NET 9. The logic is C#, the UI is Avalonia, and Codec no longer uses WinUI.

## C# core

The backend and logic stay C#. Codec depends on SteamKit2 for its Steam features: it signs in with a stored token or a QR code, reads the account's owned library, and refreshes achievement progress (`Codec.Core/Services/Steam`). The core stays C# for that reason.

If a different UI is ever added, it would be a sidecar process on top of this C# core. The core stays C#.

## Avalonia UI

The UI is Avalonia 12.1.

Avalonia gives Codec more freedom than WinUI, so it can be built as an application closer to the modern desktop stack (Electron, Tauri and the like) in look and feel, while the core stays C#.

The migration notes add these points:

- The move was a one-way replacement of the WinUI 3 interface, aimed at a quieter, more deliberate visual language than the WinUI build had.
- Avalonia's Simple theme is only a neutral foundation. Codec owns the visible control styling, so there is no Fluent material, ripple, reveal or glow effect to design around.
- Avalonia renders through Skia and HarfBuzz, the same rasteriser and text shaper behind Chromium-based apps such as Electron and CEF apps. A Codec build measured 370 MB of working set against 1188 MB for the Electron-based Claude desktop, which is why switching to Electron or Tauri was not worth it.
- Avalonia has a render-thread compositor with its own animation API, available when UI-thread animation is not enough.
- The WinUI build stayed in the repository as a visual and behavioural reference until the Avalonia build reached parity, then was removed.
- Codec stays Windows-only, with Windows integrations (Registry, DPAPI, launcher discovery, tray, file pickers) kept, and Velopack still handles install and updates.

## Layout

- `Codec.Core` is the C# logic and services: models, storage, scanning, launcher integrations, Steam, metadata and artwork, updates. It has no UI-framework types.
- `Codec.Avalonia` is the UI and the executable: views, styles, view models, tray and window handling.
- `Codec.Tests` holds the tests.
