---
name: verify
description: Start the native Sundown app with sample data, use it like a player and take a picture of the whole window. Use it before calling a visible change done.
---

# Try Sundown

Never point the app at the real library in `%LOCALAPPDATA%\Codec Game Library`. Always pass `--data-dir`.

1. Build once: `scripts/check.sh`. While working, these are enough:
   - interface: `cd ui && pnpm exec tsc --noEmit && pnpm exec vite build`. A running app reloads by itself.
   - app: `cargo build --profile fast -p codec`, result in `target/fast/sundown.exe`
   - core: `dotnet publish core/core.csproj -c Release -o target/core`, with the folder of `vswhere.exe` in `PATH` as `scripts/check.sh` sets it
2. Create the sample library: `node scripts/demo.mjs`, then copy `demo/` to a folder that may be changed.
3. Run a session and look at the pictures it saves:

   ```
   pwsh scripts/drive.ps1 -Data <copy of demo> -Out <folder> -Do 'wait 3500; shot shelf; click 100 125; wait 1200; shot details'
   ```

   Steps are `wait ms`, `move x y`, `leave`, `click x y`, `down x y` and `up x y` with moves between them for dragging, `rclick x y`, `wheel delta`, `type text`, `key code`, `size w h`, `open` to come back from the tray, `pulse ms` to measure whether the window answers meanwhile, `drag x from to ms` to pull a scroll bar up and down at the rate of a real mouse (its handle only shows after a `wheel`), and `shot name`. Positions count from the top left of a 1280 x 760 window. Sundown runs on a desktop of its own that no screen shows, so the session never disturbs whoever works at the PC, and several can run at the same time. Never use the real pointer or bring a window to the front instead. Play only reports what it would start.
4. For the first start, use an empty folder as `-Data`. Wait 4500 ms before the click on Begin, an earlier one is lost while the greeting comes in. A real scan needs the network; the games are there after about 2 seconds and their details after 5.

5. To try the start with Windows, run `sundown.exe --background --data-dir <copy>`: only the icon in the tray appears, and starting Sundown again with the same folder opens the window.

6. To try what Steam installs or removes, never touch the real one: `node scripts/steam.mjs <copy of demo>` builds a made-up Steam inside the copy. Run the session with `CODEC_STEAM=<copy of demo>/steam`, and meanwhile change a game with `node scripts/steam.mjs <copy of demo> 1190970 gone`, `loading` or `installed`. It also has licences: `1190970 owned`, `family` or `none` (a new app id takes a name as the last word, in quotes) and `account 1002` or `1001` for who is signed in. Always set the variable, or Sundown reads the real Steam.

7. The same for Epic: `node scripts/epic.mjs <copy of demo>` and `CODEC_EPIC=<copy of demo>/epic`. Then change a game with `node scripts/epic.mjs <copy of demo> Badger loading 35`, `paused`, `installed`, `updating` or `gone`. The apps are Otter (Hades), Heron (Hollow Knight, as the folder search finds it), Lynx (Celeste, with a waiting update), Badger (Cuphead), Marten (Inscryption) and Stoat (DOOM Eternal), which is not in the library yet. In a quiet session Sundown takes over Epic's games with the first such change. Always set the variable before a scan, or it reads the real launcher.
8. The same for Battle.net: `node scripts/battlenet.mjs <copy of demo>` and `CODEC_BATTLENET=<copy of demo>/battlenet`. Then change a game with `node scripts/battlenet.mjs <copy of demo> badger_retail loading 20`, `paused`, `installed`, `updating`, `removing` or `gone`. The size is only known after `paused`, so before that the app shows gigabytes. The games are otter (Hades), heron (Hollow Knight, as the folder search finds it), lynx (Celeste), badger_retail (Cuphead), marten (Inscryption), marten_classic (in the same folder) and stoat (DOOM Eternal), which is not in the library yet.

Background work (startup scan, Steam sync, artwork, updates) stays off so that pictures are repeatable. Add `-Background` to let it run. `cargo build --features devtools` opens the app to Chrome DevTools with F12.
