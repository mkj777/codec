<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/brand/hero-dark.svg">
  <img src="docs/brand/hero-light.svg" width="100%" alt="The word codec. Shrimp, a red panda, runs along it, curls up at the end and falls asleep.">
</picture>

# The fastest and calmest game library there is

Codec finds the games on your Windows PC, wherever they came from, and puts them all on one shelf. Shrimp, the red panda up there, gets across in 1.2 seconds, because that is how long a first search takes. Then he goes to sleep, and so does Codec.

<a href="https://github.com/mkj777/codec/releases/latest/download/Codec-win-Setup.exe"><img src="docs/brand/download.svg" width="260" alt="Download for Windows"></a>

Free and open source, a 19 MB download, for Windows 10 and later. No account needed. There is more on [codeclibrary.dev](https://codeclibrary.dev), or read on: [how it got here](#how-it-got-here), [what it decided](#what-it-decided), [how to build it](#development).

<img src="https://github.com/user-attachments/assets/30bc3232-82bb-4ef7-b911-bfa0946e9c39" width="100%" alt="Codec's library: on the left what you played and when, on the right the games you never played as large covers, with everything else below.">

## Fast when you ask

With 40 games on the PC, half of them stand on the shelf a tenth of a second after you press Begin. After 1.2 seconds all of them do, with their names and covers, from Steam, Epic, Riot and plain folders. Reviews, play times, trailers and the rest arrive within five seconds. You can scroll through it all the while, at 240 frames a second if your monitor goes that far.

It took a year to get there.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/brand/search-dark.svg">
  <img src="docs/brand/search-light.svg" width="100%" alt="Time of a first search. 0.3.3 from December 2025: 16 minutes. 0.7.70 from May 2026: 2 minutes. 0.8.0 from July 2026: 17 seconds. 0.10.0, now: 1.2 seconds.">
</picture>

<sub>A first search, drawn to scale. The last bar is there, it is one pixel wide.</sub>

| | 0.10.0<br>now | 0.8.0<br>Jul 2026 | 0.7.70<br>May 2026 | 0.3.3<br>Dec 2025 |
|---|---:|---:|---:|---:|
| First search, every game on the shelf | **1.2 s** | 17 s | 2 min | 16 min |
| First search, every detail loaded | **4.8 s** | 17 s | 2 min | 16 min |
| Later search, nothing new | **0.1 s** | 1.7 s | 9 s | 16 min |
| Window on the screen | **0.1 s** | 0.4 s | 0.4 s | 0.4 s |
| Memory | **28 MB** | 246 to 392 MB | 206 to 372 MB | 56 MB |
| Graphics memory | **31 MB** | 204 MB | 79 MB | 91 MB |
| Processor at rest, share of one core | **0.04 %** | 2 % | 4.8 % | 0.1 % |
| Download | **19 MB** | 82 MB | 78 MB | 36 MB |
| Unpacked | **30 MB** | 180 MB | 176 MB | 143 MB |

Until July, Codec got faster and heavier with every version. 0.10.0 is the first one that got faster and lighter.

<sub>Measured on 24 and 25 December 2026 on one PC (16 threads, 240 Hz). There were 40 games to find: 0.3.3 found 34 of them, 0.7.70 found 37, and 0.8.0 found 35 to 37, in 13 to 21 seconds. The 1.2 seconds are for games that Codec's server has met before; if yours are the first of their kind, it takes up to 2.4. Window and memory were measured in five starts each, the processor with all four running side by side, always with the same 325 games. 0.3.3 also needs .NET 9 on the PC.</sub>

The opponents here are all called Codec. If you know another game library that is faster or calmer, [open an issue](https://github.com/mkj777/codec/issues/new) with your numbers.

## Asleep when you don't

Most of the time you are not looking at your game library, you are playing. So Codec is built to do nothing, and to do it well.

- It draws a picture only when something in it has changed. An open window that nobody touches costs next to no processor time.
- The part that searches is a program of its own, and it ends two seconds after its last task.
- Work you did not ask for runs at the lowest priority Windows has.
- In the tray, Codec is an icon and 2.5 MB of memory. It can start with Windows if you like, and then waits until the PC is calm and no game fills the screen before it looks for anything new.
- No ads, no shop, no news, no friends list, no telemetry. Codec goes online for game data and updates, and for nothing else. Its own server writes nothing down.

## What it does

- Finds games from Steam, Epic Games, Riot Games and third-party downloads, and takes any other program by hand.
- Gives every game a page: artwork, developer, release date, price, reviews, HowLongToBeat times, controller support, screenshots, trailers and the timeline of its franchise.
- Connects to Steam with a QR code, adds the games you own and shows your achievements.
- Starts each game through the launcher it belongs to, and installs Steam games that are not there yet.
- Filters, sorts, searches, and keeps your favourites at the top.
- Updates itself.

## How it got here

Codec has been built three times in less than fifteen months: with WinUI, with Avalonia, and now in Rust, with a renderer of its own.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/brand/trace-dark.svg">
  <img src="docs/brand/trace-light.svg" width="100%" alt="Commits per day from October 2025 to December 2026. First commit on 4 October 2025, first roadmap on 22 December, version 0.7.2 in April, 0.8.0 in July, WinUI replaced by Avalonia in August for 0.9.0, which was never released, the third build, 0.10.0, on 24 December 2026. February and October 2026 are empty.">
</picture>

<sub>Every spike is a day with commits, every dot a release. About 440 commits happened on 64 of 447 days. The naps are real: not one commit in February, not one in October.</sub>

### October 2025: add, start, remove

The first commit is from 4 October 2025, 14:03. At 15:47 there is an app that can add a game, start it and remove it again. Eleven days later comes the question that has kept Codec busy ever since: a game folder is full of programs, and only one of them is the game. The commit calls its answer a "complex algorithm to find correct start .exe of games". It has been rewritten about five times since.

### December 2025: one night, two installers

Steam retires the list of apps the search was built on. The same night, Codec gets its first installer. From the commit log, shortened:

```text
19:07  changed gamescanservice (steam applist deprecated)
19:21  updated logo and added loading bar
00:32  working msix package, needs certificates installed local machine and on current user
01:33  implemented innosetup script to compile an installer instead of msix
02:38  remove almost all of the language packages (500mb less)
```

The first installer lasted 61 minutes. The second one went out four days later, with the first release.

### 22 December 2025: a roadmap at three in the morning

At 3:08 the first issue is written, at 3:47 the twenty-second. That was the roadmap. Seventeen of them are closed, four more are answered by the version you are reading about. The last one is [#2](https://github.com/mkj777/codec/issues/2), "extreme detail mode on gamedetails". It has no description.

<details>
<summary>All 22</summary>

- [x] [#1](https://github.com/mkj777/codec/issues/1) A website
- [ ] [#2](https://github.com/mkj777/codec/issues/2) Extreme detail mode
- [x] [#3](https://github.com/mkj777/codec/issues/3) Steam achievements
- [x] [#4](https://github.com/mkj777/codec/issues/4) Sorting
- [x] [#5](https://github.com/mkj777/codec/issues/5) Last played
- [x] [#6](https://github.com/mkj777/codec/issues/6) A settings button that works
- [x] [#7](https://github.com/mkj777/codec/issues/7) A Play button that works
- [x] [#8](https://github.com/mkj777/codec/issues/8) Screenshots and trailers in full size
- [x] [#9](https://github.com/mkj777/codec/issues/9) A first-run guide
- [x] [#10](https://github.com/mkj777/codec/issues/10) All Steam reviews, not some
- [x] [#11](https://github.com/mkj777/codec/issues/11) Logos of one size
- [x] [#12](https://github.com/mkj777/codec/issues/12) Covers that say which game they are
- [x] [#13](https://github.com/mkj777/codec/issues/13) Screenshots for games outside Steam
- [x] [#14](https://github.com/mkj777/codec/issues/14) Facts you can tell apart
- [x] [#15](https://github.com/mkj777/codec/issues/15) A better game database
- [x] [#16](https://github.com/mkj777/codec/issues/16) A better search
- [x] [#17](https://github.com/mkj777/codec/issues/17) Covers that answer the mouse
- [x] [#18](https://github.com/mkj777/codec/issues/18) A nicer empty library
- [x] [#19](https://github.com/mkj777/codec/issues/19) A better place for the Add button
- [x] [#20](https://github.com/mkj777/codec/issues/20) Searches after the first one
- [x] [#21](https://github.com/mkj777/codec/issues/21) Code that is easier to change
- [x] [#22](https://github.com/mkj777/codec/issues/22) A search field

</details>

### January 2026: Shrimp moves in

<img src="docs/brand/shrimp-standing.svg" align="right" width="96" alt="Shrimp, standing upright.">

Version 0.5.0 introduces a mascot, a red panda named Shrimp. The same release notes list a known issue: "play and settings buttons are placeholders and not functional". So the Play button did nothing yet, but somebody was already asleep in the sidebar. It took until December to understand that he was the specification.

### April 2026: the Play button

Half a year after the first commit, 0.7.2 says it: "Play Button now implemented!" One day later, [Leon](https://github.com/LeMIT2427) tries Codec on another PC and reports two bugs. [The search crashes](https://github.com/mkj777/codec/issues/57) unless Codec runs as administrator. [Adding a game by hand fails](https://github.com/mkj777/codec/issues/58) if it does.

It becomes the busiest month so far. A search used to show nothing until it was over. Now the games appear one by one, although you wait 14 minutes for the first. A better database replaces the old one, and by May that first game is there after five seconds. Riot's games are found. Codec learns to update itself, with a new installer that does not know the old one, and release notes that have to shout: "MAKE SURE you uninstall OLD instances of Codec!!"

### July 2026: 0.8.0

Scan a QR code, and every game you own on Steam is there. There are filters, favourites, a new look and a line in the release notes that sounds relieved: "30+ Issues closed :)". It is the best Codec so far, and the last one built with WinUI.

### August 2026: 0.9.0, the version nobody got

The wish is from 28 June, an [issue](https://github.com/mkj777/codec/issues/188) of four words: "switch to avalonia UI". On 11 August at 15:50, everything that is not interface moves out into a part of its own. At 16:39 WinUI is gone and Avalonia draws the window. The swap takes 49 minutes, the polish more than four months. The motion is rebuilt, the library learns to survive a crash, and the whole product is written down as 68 stories, each with its tests. No version before it took as much work: 30,000 new lines, nearly twice as many as any other, and four times the tests.

It looked right. But a first search now took 42 seconds, an open window kept 240 MB of memory and up to 7&nbsp;% of a processor core, and building the interface never became fun. So 0.9.0 was never released.

That was half a year, from the wish to the last commit, and little of it is lost. The window stayed behind, but the look, the stories, more than 400 of the tests and 86&nbsp;% of the code behind the window moved on into 0.10.0.

### December 2026: 0.10.0, the third build

The brief fits in one line: the most efficient desktop app there has ever been.

So the window, the drawing and the library are written again, in Rust, directly on the graphics card. The interface is TypeScript, HTML and CSS, like a website, but without a browser underneath. The part that knows Steam stays in C#, because [SteamKit2](https://github.com/SteamRE/SteamKit) is C#, and nothing else comes close to it.

Then the search. Looking through the PC was never the problem, that takes 0.15 seconds. The time went into waiting for other people's servers. Now up to ten questions share one request, no game waits for another, and each one goes on the shelf as soon as it has a name and a cover. The first search went from 42 seconds to 10, and from there to 1.2.

### One page, four times

| March 2026 | April 2026, 0.7.2 |
|---|---|
| <img src="https://github.com/user-attachments/assets/3c9519f1-42f4-43c6-b7be-0829cf5c970d" alt="The page of the game Hades in March 2026: artwork on top, a screenshot and small facts below."> | <img src="https://github.com/user-attachments/assets/2f8d4ff8-4b06-4b8b-8592-f43897c917c2" alt="The same page in April 2026, now with the list of games and Shrimp on the left and a large orange Play button."> |
| **July 2026, 0.8.0** | **Today, 0.10.0** |
| <img src="https://github.com/user-attachments/assets/469b33cf-7ccc-4b02-ad76-4f3c8f1d9979" alt="The same page in July 2026, with rounded buttons and a new font."> | <img src="https://github.com/user-attachments/assets/33f9d2fe-0f67-4087-ae39-92a8a748b860" alt="The same page today: artwork across the top, a small dark Play button that leaves it alone, achievements, and on the left the games in the order they were played."> |

### What went wrong on the way

| The problem | What became of it |
|---|---|
| Steam retired the list of apps that the search relied on. | Codec reads what the launchers leave on your disk, and asks Steam directly. |
| The first installer wanted a certificate, installed twice, by hand. | It lasted an hour. |
| The app carried 500 MB of language files. | Gone the same night. |
| The search crashed without administrator rights, adding a game failed with them. | Neither needs them any more. |
| A search took 16 minutes and showed nothing until the end. | 1.2 seconds, and you can watch. |
| The first game database was out of date. | It is asked third now, after Steam and IGDB. |
| Resident Evil 2 was found as Resident Evil 4, and SimCity as SimCity 4 Deluxe. | Both carry their own names. |
| Too many programs counted as games. | Tools stay out. Those you have from Steam still get in, Godot for example, and leave with "Hide and ignore". |
| Riot's games were added again with every search. | Codec recognises them by their folder. |
| A new installer did not know the old one, so people had two Codecs. | Every release is installed, updated and removed by a machine before you get it. |
| Codec froze at the start once Steam was connected. | The window is there after a tenth of a second and waits for nobody. |
| Trailers opened in a window of their own, and their player weighed 283 MB. | Windows plays them, on the page they belong to. |
| Six quick clicks started six Codecs that wrote over each other's library. | One library has one Codec. |

## What it decided

Since August, decisions get one dated line each in [docs/decisions.md](docs/decisions.md). These made Codec what it is.

| Codec | because |
|---|---|
| draws its window itself, in Rust. | WinUI and Avalonia both took 240 MB and more to show a shelf of covers. |
| has an interface made of TypeScript, HTML and CSS, without a browser. | That is the most pleasant way to build one, and a browser would have cost all the memory again. |
| keeps C# for Steam and for the search. | SteamKit2 has no equal in Rust, and more than 400 tests already knew that this part works. |
| lets that part end when there is nothing left to do. | What does not run costs nothing. |
| did not rewrite the search in Rust. | It was fast already. The waiting was rebuilt instead. |
| asks the game databases through a small server of its own, in Rust. | They want a key, and an app that is open to everybody cannot keep one. The server gets by with 10 MB of memory. |
| shows a game as soon as it has a name and a cover. | Waiting for all the details kept 40 finished games away for ten seconds. |
| gives a search you started the whole PC, and everything else only what is left. | The one should never keep you waiting, the other should never be noticed. |
| does not start with Windows until you switch it on. | It would cost almost nothing, but the start of your PC is yours. |
| never writes over a library it cannot read. | A damaged one is set aside and the backup returns, a locked one is waited for. |
| is grey. | Your covers are colourful enough. |
| is released by a tag, and only after a machine has tried it out. | See the installers above. |

## What comes next

No dates and no promises, but this is what the list says:

- Searches of their own for [GOG](https://github.com/mkj777/codec/issues/119), [Battle.net](https://github.com/mkj777/codec/issues/120), [EA](https://github.com/mkj777/codec/issues/117), [Ubisoft](https://github.com/mkj777/codec/issues/118), [Xbox](https://github.com/mkj777/codec/issues/124), [Minecraft](https://github.com/mkj777/codec/issues/116) and [HoYoPlay](https://github.com/mkj777/codec/issues/121). Until then, Codec finds many of their games by their folders.
- [Correct a game](https://github.com/mkj777/codec/issues/96) that was taken for another one.
- A [big screen mode](https://github.com/mkj777/codec/issues/136) with [controller support](https://github.com/mkj777/codec/issues/44).
- [Uninstall](https://github.com/mkj777/codec/issues/107) a game from its page.
- [Designs made by others](https://github.com/mkj777/codec/issues/23).
- [Petting Shrimp](https://github.com/mkj777/codec/issues/67).

## Installation

[Download the installer](https://github.com/mkj777/codec/releases/latest/download/Codec-win-Setup.exe) and run it. From then on Codec updates itself. You need Windows 10 or later, x64.

The installer is not signed yet, so Windows may stop it once: choose "More info", then "Run anyway".

## Development

You need Windows 10 or later, [Rust](https://rustup.rs) 1.98, [Node](https://nodejs.org) 24, [pnpm](https://pnpm.io) 11, the [.NET SDK 10 or newer](https://dotnet.microsoft.com/download/dotnet/10.0) and the C++ workload of the Visual Studio Build Tools.

```bash
git clone https://github.com/mkj777/codec.git
cd codec
scripts/check.sh                                         # builds and tests everything
node scripts/demo.mjs                                    # makes a sample library in demo/
cargo run --profile fast -p codec -- --data-dir demo     # starts Codec with it
```

To work on the interface, run `pnpm exec vite build --watch` in `ui/`; the running app reloads by itself.

How the parts fit together is in [docs/architecture.md](docs/architecture.md), how Codec should look and sound in [docs/design-system.md](docs/design-system.md).

### Build

```powershell
.\scripts\package.ps1 -Version 0.10.0
```

The app goes to `target\package`, the installer and the update package to `target\releases`.

A release is a tag on `master`: `v0.10.0` builds that version, tries it out and publishes it. Nothing else does.

## Thanks

- [Leon Terme](https://github.com/LeMIT2427) for the idea, help with the concept and the first bug reports
- [SteamKit2](https://github.com/SteamRE/SteamKit) for the Steam integration
- [Blitz](https://github.com/DioxusLabs/blitz) for style and layout without a browser
- [Stefan Gabriel Craescu](https://github.com/Deadlock-too) for [howlongtobeat-ts](https://github.com/Deadlock-too/howlongtobeat-ts), which brought Codec its first HowLongToBeat times

Codec is released under the [MIT License](LICENSE).
