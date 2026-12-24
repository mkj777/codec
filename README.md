<img src="https://github.com/user-attachments/assets/b935f0ff-bf2b-4c9e-8a09-de25201c729d" align="left" width="130" alt="Codec's sleeping red panda" style="margin-right: 15px;"/>

### Codec

Codec is a clean, fast Windows game library that finds all your games, from Steam to third-party downloads, and works alongside the launchers you already use.

<br clear="left"/>

<img width="1280" alt="Codec's library" src="https://github.com/user-attachments/assets/da843a60-9dcb-4580-9912-2abcb4c09724" />

### Features

- Finds your games from Steam, Epic Games, Riot Games and third-party downloads within seconds, and lets you add any executable by hand.
- Fills every game with artwork and facts: developer, release date, reviews, HowLongToBeat times, screenshots, trailers and its franchise timeline.
- Connects to Steam by QR code to add the games you own and show your achievement progress.
- Launches each game through its own launcher, or installs it through Steam if it is not installed.
- Filter by installed or recently played, sort, search, and keep favourites at the top with a right-click.
- Starts with Windows if you like, and keeps the library up to date without being noticed.

### Installation

Download Codec from the [website](https://codeclibrary.vercel.app/), or get `Codec-win-Setup.exe` from the [releases](https://github.com/mkj777/codec/releases/latest). Codec updates itself.

Requires Windows 10 or later, x64.

### Development

Prerequisites: Windows 10 or later, [Rust](https://rustup.rs) 1.98, [Node](https://nodejs.org) 24, [pnpm](https://pnpm.io) 11, [.NET SDK 10 or newer](https://dotnet.microsoft.com/download/dotnet/10.0) and the C++ workload of the Visual Studio Build Tools.

```bash
git clone https://github.com/mkj777/codec.git
cd codec
scripts/check.sh                                         # builds and tests everything
node scripts/demo.mjs                                    # makes a sample library in demo/
cargo run --profile fast -p codec -- --data-dir demo     # starts Codec with it
```

To work on the interface, run `pnpm exec vite build --watch` in `ui/`; the running app reloads by itself.

### Build

```powershell
.\scripts\package.ps1 -Version 0.9.0
```

The app goes to `target\package`, the installer and the update package to `target\releases`.

A release is a tag on `master`: `v0.9.0` builds that version, tries it out and publishes it. Nothing else does.

### Thanks

- [Leon Terme](https://github.com/LeMIT2427) for the idea and help with the concept
- [SteamKit2](https://github.com/SteamRE/SteamKit) for the Steam integration
- [Stefan Gabriel Craescu](https://github.com/Deadlock-too) for [howlongtobeat-ts](https://github.com/Deadlock-too/howlongtobeat-ts), behind the HowLongToBeat times
