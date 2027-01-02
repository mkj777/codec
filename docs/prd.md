# PRD: Sundown

Status as of 2026-12-13, branch `feat/avalonia-ui-migration`. This document records what Sundown is and does today. It is the reference for finishing the Avalonia migration: every user story carries a status, and its acceptance criteria are the checks to run before the migration counts as done. How things look and move is in `design-system.md`, how they are built in `architecture.md`, and why in `decisions/` and, up to 2027-01-01, in `decisions.md`.

## 1. Introduction

Sundown is a Windows desktop game library. It finds the games on a PC wherever they came from (Steam, Epic Games, Battle.net, Riot Games, third-party downloads, executables added by hand), enriches them with metadata and artwork, and launches them through the paths and launchers they already use. It works alongside those launchers, not instead of them.

The problem it solves: a PC collection is split across launchers and folders, each with its own UI. Sundown gathers it into one fast, searchable shelf and shows only what the player needs: the game, the facts worth knowing, and how to start it.

Sundown was first built on WinUI and then moved to Avalonia (decision of 2026-08-11). Since 2026-12-24 a native app in Rust carries the same feature set; the C# core stays. The status marks and ticked boxes below are those of the Avalonia build and its tests; ticks for the C# core hold for both apps. In the native app every story is built, and what was checked there is listed in its pull request.

## 2. Goals

- One library for every game on the PC, whatever its source, without the player maintaining it.
- Find a game in seconds: search, or one of the choices it offers.
- Show the facts that help decide what to play, and nothing more.
- Launch or install any game in one click through its own platform path.
- Feel like a modern, custom application, not stock Windows UI, and stay fast while doing it.
- Never lose or damage the player's library.
- Ship and update itself without the player doing anything.

## 3. Status key

Each story is marked with one of:

- **Verified**: built on Avalonia and checked in the running app (the parity run of 2026-09-12 or later runtime checks).
- **Built, unverified**: present in the Avalonia code, but not yet checked in the running app.
- **Gap**: missing on Avalonia, or known to be broken.

A ticked box means a passing test exercises that criterion: a headless Avalonia session on the real window (click, key, render) or a unit test of the behaviour; a source check counts only for criteria that are themselves structural. An unticked box is untested, or can only be checked by hand (a real Steam account, the packaged Velopack update and uninstall, `-silent` against real Steam, recall on a real machine). For UI stories, "verify in the running app" means the headless session in `Codec.Tests/Ui`, which never moves the user's pointer.

## 4. User stories

### Launch and first run

#### US-001: Startup sequence covers the library load
**Status:** Verified
**Description:** As a player, I want Sundown to open on my own collection with a short branded intro, so that I never see an empty or half-built shelf.

**Acceptance Criteria:**
- [ ] The startup overlay shows eight cover tiles from the player's cached covers in two rows of four, the sweep and the app icon, following the launch timings in `design-system.md`.
- [ ] The overlay stays until both a 2.2 s floor and the library load are done, then leaves over 300 ms.
- [ ] A failed library load still dismisses the overlay.
- [ ] With Windows animations off, the resting composition shows for 450 ms and leaves without motion.
- [ ] Background work (icons, install states, scan, Steam's games, image refresh) starts only after the shelf is on screen.
- [ ] Verify in the running app.

#### US-002: Startup is smooth
**Status:** Built, unverified
**Description:** As a player, I want the launch animation and the first seconds after it to run without stutter, so that Sundown feels fast from the first frame.

**Acceptance Criteria:**
- [ ] The startup overlay animates without visible dropped frames in a Release build started without a debugger.
- [x] The UI thread is never blocked longer than 50 ms during the first 10 s after launch (measured by posting work from a background thread and timing when it runs).
- [ ] The same measurement is recorded for a Debug build, and any difference is explained.
- [ ] Verify in the running app.

Note: stutter was seen only with the Visual Studio debugger attached and is put down to the debugger.

#### US-003: Onboarding welcomes a first-time player
**Status:** Verified
**Description:** As a new player, I want a short welcome that explains Sundown in one sentence, so that I know what happens next.

**Acceptance Criteria:**
- [x] With no library and onboarding not completed, Sundown opens on the welcome step: title, one-line explanation, Begin, the sleeping mascot.
- [ ] A step indicator shows where the player is.
- [ ] Minimize, maximize and close stay usable over onboarding.
- [ ] Verify in the running app.

#### US-004: Onboarding runs the first scan
**Status:** Built, unverified
**Description:** As a new player, I want my games to be found while I watch, so that I see Sundown working without waiting on a blank screen.

**Acceptance Criteria:**
- [x] Begin starts a full scan without a pause before it; the title and a sweeping hairline show it is working.
- [x] From the first found game until the end of the scan covers fly into the crate without a pause, new ones first, then known ones again. They come from both sides of the window and stay in the crate until the next one takes their place.
- [x] Games the player owns or has from the Steam family but has not installed arrive in the same animation. It goes on until they have their covers.
- [x] When all of them are there the hairline gives way to "Open library" and the title reads "Your shelf is ready." The number on the crate is what the library then shows.
- [x] Below the title stands one column for each place games came from (Steam, Steam family, Epic Games, Battle.net, Riot Games, added manually, other folders): its sign, a large number, and how many of them are installed and not installed. It grows with the search.
- [x] The window answers all the while, also with hundreds of games.
- [x] Onboarding is not dismissed by games arriving; only the player leaves it, through "Open library".
- [ ] Verify in the running app.

#### US-006: A damaged library is not mistaken for a fresh install
**Status:** Built, unverified
**Description:** As a player whose library file is damaged, I want Sundown to say so and keep its hands off, so that I do not lose my library to a new setup.

**Acceptance Criteria:**
- [x] If `library.json` cannot be read but the backup can, the backup is loaded and the notice "Library restored from backup" shows.
- [x] If neither can be read, the notice "Library could not be read" shows, the original file is set aside on disk, and the session offers no onboarding and runs no scan.
- [x] Covered by tests with a corrupt file in a temp folder.

### Library

#### US-010: Shelf of covers
**Status:** Verified
**Description:** As a player, I want my games as a grid of covers, so that I recognise them at a glance.

**Acceptance Criteria:**
- [ ] Covers are 2:3 around a 204 px target with a 26 px gap; the column count follows the window width.
- [x] No titles under covers and no Continue hero.
- [ ] Wide artwork is letterboxed whole on the card surface, never cropped or blurred.
- [ ] The shelf scrolls under the window controls to the top edge; at rest the first row sits 12 px below them.
- [ ] Verify in the running app at 980, 1280 and 1920 px wide.

#### US-011: Cover hover and press
**Status:** Verified
**Description:** As a player, I want a cover to come forward under the pointer, so that I know what I am about to open.

**Acceptance Criteria:**
- [ ] Hover scales a cover to 1.055 over 300 ms with the deeper shadow and a ring in the cover's own art colour; press settles to 1.015.
- [ ] A hovered cover is never clipped at the shelf's edges.
- [ ] Verify in the running app.

#### US-012: Installed state reads on the cover
**Status:** Verified
**Description:** As a player, I want to see which games are installed, so that I know what I can play right now.

**Acceptance Criteria:**
- [ ] An uninstalled game's cover rests in greyscale and takes its colour back under the pointer.
- [x] Install states refresh in the background after launch.
- [ ] When Steam has installed or removed a game of the library, in whichever of its library folders, its page, cover and rail row follow within a few seconds, without a scan, and also while Sundown is in the tray.
- [ ] The same holds for Epic's new launcher and for Battle.net.
- [x] A game that Steam, Epic or Battle.net is still downloading for the first time does not say "Play". One with a waiting or running update stays installed.
- [x] A game that Steam has just installed shows its size in Game Settings at once.
- [x] A library folder that cannot be reached leaves its games as they are, and so does a file of Epic's launcher or Battle.net that cannot be read or understood.
- [ ] Verify in the running app.

#### US-013: The shelf opens on what is installed
**Status:** Verified
**Description:** As a player, I want to see what I could start right now, so that opening Sundown already answers what I came for.

**Acceptance Criteria:**
- [x] Without a search or a choice the shelf shows installed games under "Installed games", favourites first, then by name.
- [x] A search looks at every game, so an uninstalled one can still be found.
- [x] The first heading stands on the line of the window controls; no empty strip lies above the shelf.
- [x] Under the pointer a cover shows when it was last played and a button that starts or installs it.

#### US-014: Not played yet
**Status:** Verified
**Description:** As a player looking for something new, I want the games I own but never started in front of me, so that I choose instead of scrolling.

**Acceptance Criteria:**
- [x] One row of larger covers above "Installed games" shows installed games without a session, the shortest main story first, each with its hours.
- [x] The row appears once anything was played, and only holds games from Steam: for other sources Sundown knows only what it started itself.
- [x] A game started from the row keeps its place until Sundown closes.
- [ ] A launch from Sundown sets the game's last-played time; Steam's play history sets it for Steam games.

#### US-014a: Installed with nothing installed
**Status:** Built, unverified
**Description:** As a player with nothing installed, I want the Installed view to say so with a wink, so that an empty shelf is not mistaken for a broken one.

**Acceptance Criteria:**
- [x] With games in the library but none installed, the shelf says "None installed! Wow, do you even need me?" without the empty library's actions.
- [x] A search or a choice with no results says "Nothing found" instead.
- [ ] Verify in the running app.

#### US-015: Choices in the search
**Status:** Verified
**Description:** As a player, I want the rare questions (what is large, short, new, not installed, from one launcher) answered where I search, so that nothing of it stands in the way the rest of the time.

**Acceptance Criteria:**
- [x] A click into the empty search, or Ctrl+F, opens the choices: All games, Not installed, Under 10 hours, Largest first, Newest first, and the sources when there is more than one.
- [x] A choice with no game in it is not offered.
- [x] A choice fills the whole shelf, names it in the heading, and shows on each cover what it orders by.
- [x] It stands in the search as a chip; a click on it, Backspace or Escape takes it away. It is not remembered.

#### US-019: Empty library
**Status:** Built, unverified
**Description:** As a player with no games, I want a calm empty state with the next step, so that I know how to fill the library.

**Acceptance Criteria:**
- [ ] With no games after loading, the shelf shows the sleeping mascot, "Nothing here yet.", "Add games" and "Scan a folder".
- [ ] Verify in the running app.

#### US-020: Mark favourites by right-click
**Status:** Verified
**Description:** As a player, I want to mark games as favourites, so that they stay at the top and are easy to find.

**Acceptance Criteria:**
- [ ] Right-clicking a cover or a rail row opens Sundown's own context menu at the pointer with "Add to favourites" or "Remove from favourites"; right-click is the only way to favourite.
- [ ] Above it the menu offers "Play", or "Install" for a Steam, Epic or Battle.net game that is not installed, which do what the button on the game page does, and "Open folder"; below it "Uninstall" for an installed game from Steam, Epic's new launcher or Battle.net. An entry that cannot do anything for the game is absent.
- [ ] The menu stays inside the window near its edges.
- [ ] Right-clicking a rail row opens the menu; elsewhere in the rail a right-click does nothing.
- [ ] The menu does not open while a modal surface is open; clicking outside or Escape closes it.
- [x] A favourite carries its mark in its rail row and sorts first.
- [x] The state is saved in the library.
- [ ] Verify in the running app.

### Rail (sidebar)

#### US-021: The rail is the history
**Status:** Verified
**Description:** As a player, I want to see what I played and when, so that I find my way back to it.

**Acceptance Criteria:**
- [x] The rail holds the search and below it every installed game under headings in the design's colour. What was played comes first, latest on top: This week, This month, months by name, then years.
- [x] What was never played stands at the end under "Never played", by name. Games that are not installed stand in the rail only while "All games" or "Not installed" is chosen in the search, after the installed ones. Before anything was played that is the whole list, so the first start never shows an empty rail.
- [x] Above all that stands "Downloads" while there are any: the games Steam, Epic or Battle.net is installing, with their share or, while that is unknown, their gigabytes, then those installed within the last two weeks and not played since. Once played a game moves to its place in time. No game stands in the rail twice.
- [x] Each row shows the game's icon (or a placeholder) and its name, truncated rather than scrolling sideways. A game that is no longer installed is muted.
- [x] Rows answer in the design's wash on hover and selection; the current game is marked however it was opened.
- [x] The list fades out at the lower edge of the window. With no games it says "Your games show up here."
- [x] Neither a wordmark, nor the mascot, nor Options stands in the rail.

#### US-022: Rail hover stays smooth
**Status:** Built, unverified
**Description:** As a player, I want moving the pointer up and down the rail to feel instant, so that the list never seems to lag behind me.

**Acceptance Criteria:**
- [ ] Sweeping the pointer across the rail at normal speed leaves no row stuck in a hover state after the pointer has left it.
- [ ] No more than two rows are visibly mid-fade at once.
- [ ] The UI thread stays under 16 ms per frame during the sweep in a Release build.
- [ ] Verify in the running app.

Note: lag and stuck hover states were reported with the Visual Studio debugger attached and are put down to the debugger.

#### US-023: Search
**Status:** Verified
**Description:** As a player, I want to type part of a name and see matching games, so that I find any game in seconds.

**Acceptance Criteria:**
- [x] Search is fuzzy and fills the shelf; the rail keeps showing the history. Names that begin with the words come first. Enter opens the first game, Down moves to it.
- [ ] Ctrl+F focuses search and does nothing under an overlay or while the library is still arriving.
- [x] With no match, the shelf says "Nothing found".
- [ ] The field has no border; hover and focus lift its fill.
- [ ] Verify in the running app.

#### US-024: Set the width of the rail
**Status:** Verified
**Description:** As a player, I want to drag the rail wider or narrower, so that long names fit or the covers get more room.

**Acceptance Criteria:**
- [x] Dragging the right edge of the rail sets its width between 200 and 400; the page beside it keeps at least 740, also when the window shrinks.
- [x] The width is saved and restored, and a double click on the edge brings 240 back.
- [x] The edge can be reached with Tab and moved with Left and Right.
- [x] The rail cannot be hidden.
- [x] Verify in the running app.

### Game Details

#### US-030: Open a game's page
**Status:** Verified
**Description:** As a player, I want to open a game from the shelf or the rail and see its page, so that I can decide whether to play it.

**Acceptance Criteria:**
- [ ] Clicking a cover or a rail row crossfades to Game Details; Back, Escape, Backspace or right-click return to the shelf one layer at a time.
- [ ] The art fills the upper three fifths and reaches the window's top edge; the facts sit in the lower two.
- [ ] Where a game has a logo, the logo is the title; without one, the name stands in a shade.
- [ ] The top scrim and the corner glow adapt to the art's brightness.
- [x] A game opened before its details arrived says "Loading details" in their place, under a sweeping hairline; it can be played already.
- [ ] Verify in the running app.

#### US-031: Facts at a glance
**Status:** Verified
**Description:** As a player, I want the key facts in columns, so that I can compare games quickly.

**Acceptance Criteria:**
- [ ] Facts show as label over value: developer, publisher, release date, genre, game modes, themes, age rating, controller support, price, folder size, Steam reviews, HowLongToBeat (main story, completionist), Steam achievements with a progress hairline, as far as the data exists.
- [ ] A fact with no data is left out, not shown empty.
- [ ] The layout switches between comfortable (from 900 px), compact (from 680) and tight, as in `design-system.md`.
- [ ] Verify in the running app at 980, 1100 and 1400 px.

#### US-032: Description, platforms and links
**Status:** Verified
**Description:** As a player, I want the description, platforms and outside links, so that I can read more if I want.

**Acceptance Criteria:**
- [ ] The description, platforms, and links (Website, Steam, IGDB, RAWG) follow the WinUI page's order.
- [x] Links open in the default browser.
- [ ] Verify in the running app.

#### US-033: Media: screenshots and trailers
**Status:** Verified
**Description:** As a player, I want to look through a game's screenshots and trailers, so that I see what it plays like.

**Acceptance Criteria:**
- [ ] Media opens an overlay; Previous and Next, and Left and Right on the keyboard, step through the items.
- [ ] Trailers do not autoplay; Play, Pause and seeking (click and drag) work; no second VLC window opens.
- [ ] The overlay's title and close button sit on one centre line.
- [ ] Clicking the scrim, the close button or Escape closes it.
- [ ] Verify in the running app.

#### US-034: Franchise timeline
**Status:** Verified
**Description:** As a player, I want to see the other games of a franchise on a timeline, so that I know where this one fits.

**Acceptance Criteria:**
- [ ] The franchise overlay shows a line with a dot per entry, alternating above and below, with platform logos under the year.
- [x] Mainline, Extended and All chips each show their count; exactly one is selected.
- [x] The mouse wheel scrolls the timeline: down goes right, up goes left, with a soft stop at either end.
- [ ] Verify in the running app.

#### US-035: Owned on Steam too
**Status:** Built, unverified
**Description:** As a player who has a game from another source and also owns it on Steam, I want to be told, so that I can choose where to play it.

**Acceptance Criteria:**
- [ ] The page says "You also own this on Steam" for such a game.
- [ ] Verify in the running app.

### Play and install

#### US-040: Play an installed game
**Status:** Built, unverified
**Description:** As a player, I want one Play button that starts the game the right way, so that I never think about launchers.

**Acceptance Criteria:**
- [x] Play starts the game through its platform (Steam, Epic, Riot URI, Battle.net) or its executable.
- [ ] A Battle.net game starts directly, each edition of World of Warcraft included, also while Battle.net is closed. Battle.net's window goes away once the game runs and does not come back after it.
- [x] A Battle.net game whose start name is unknown opens its page in Battle.net.
- [ ] Play shows launch feedback ("Launching game") and returns to rest after it.
- [ ] A launch failure shows "Sundown couldn't start this game" and a missing target "Missing launch target".
- [x] A game whose file is gone keeps Play pressable; pressing it shows "Couldn't start <name>" with the missing file's name and the way out (choose the new file in Game Settings), and does not set last played. (QA LIB-009)
- [x] The launch sets the game's last-played time and saves the library.
- [ ] Verify in the running app with a Steam, an Epic, a Battle.net and an executable game.

#### US-041: Install a game that is not installed
**Status:** Built, unverified
**Description:** As a player, I want to install an owned game from its page, so that I do not have to open its launcher first.

**Acceptance Criteria:**
- [ ] For an uninstalled Steam game the action reads "Install through Steam" and asks Steam to install it.
- [ ] For an uninstalled Epic game it reads "Install through Epic Games" and Epic opens its own install dialog. Closing that dialog changes nothing in Sundown.
- [ ] For an uninstalled Battle.net game Battle.net opens its own install dialog, with the region of the games already there. Closing it leaves no trace.
- [x] The old Epic Games Launcher is not asked to install or uninstall.
- [ ] A failed request shows "Couldn't ask Steam to install <name>", or Epic Games or Battle.net.
- [ ] While Steam installs the game, its page says "Installing" instead of "Install", and so does its cover wherever it shows. It also stands on the shelf from then on, in front of the installed games. Once something has loaded it adds the share that is installed, the same number Steam shows, and the page also how much is downloaded and how fast. A paused download offers "Install" again.
- [x] For Epic the same places show the share, the gigabytes and the speed of what is installed, since Epic does not say how much it has loaded.
- [x] For Battle.net they show the gigabytes and the speed, and the share as soon as Battle.net names the full size.
- [ ] Once the player has confirmed Steam's dialog, Sundown comes back to the front and Steam's window closes, as with its X; Steam goes on in the tray. Nothing moves when the player has gone on to another program meanwhile. After Epic's dialog Sundown comes back as well, and Epic's window is minimized, so Epic goes on loading. Battle.net's window closes, or is minimized when closing it would quit Battle.net.
- [ ] Verify in the running app.

#### US-041a: Uninstall a game through its launcher
**Status:** Built, unverified
**Description:** As a player, I want to uninstall a Steam, Epic or Battle.net game from Sundown, so that I get its space back without looking for it in its launcher.

**Acceptance Criteria:**
- [x] An installed game from Steam, Epic's new launcher or Battle.net offers "Uninstall" in its context menu and in Game Settings. A game that is not installed or comes from elsewhere does not.
- [ ] The launcher asks before it removes the game, so Sundown does not ask as well; a notice says to confirm there. Cancel changes nothing.
- [x] The launcher does the uninstalling (`steam://uninstall/<id>`, `com.epicgames.launcher://apps/<id>?action=uninstall`, Battle.net's uninstaller); Sundown never deletes a game's files or saves.
- [ ] Afterwards the game shows as not installed without a scan (US-012) and an owned one stays in the library with "Install".
- [ ] Once it is gone a notice says "Uninstalled". Its page closes when the game leaves the library with it: a Steam game while "Games not installed" is switched off or that neither the account nor its family has, an Epic game while owned Epic games are switched off.
- [ ] As soon as the game is gone, Sundown comes back to the front and the launcher's window is put away as after an install. The launcher keeps running. Nothing moves when the player has gone on to another program.
- [ ] When the launcher cannot be asked, a notice says so.
- [ ] Verify with a real Steam game, a real Epic game and a real Battle.net game.

#### US-041b: Owned Epic games
**Status:** Built, unverified
**Description:** As a player, I want the games I own on Epic in my library before they are installed, so that I can pick one without opening Epic's launcher.

**Acceptance Criteria:**
- [x] Games owned on Epic that are not installed are in the library with "Install". They come from the list that Epic's new launcher keeps on the PC, without a sign-in in Sundown.
- [ ] "Owned Epic games" on the Library page of Options switches them off and on. It is on at first and shows once the library has an Epic game.
- [x] One that the library also shows from elsewhere, such as Steam, does not show a second time until it is installed through Epic.
- [x] Unreal Engine, plugins, add-ons and mod kits do not show up. A game Epic's catalog does not know yet waits until it does.
- [ ] A game claimed in Epic's store is there after the launcher has been open once.
- [ ] Verify with the real launcher.

#### US-042: Launch Steam quietly
**Status:** Built, unverified
**Description:** As a player, I want Steam to start in the background when a game needs it, so that its window does not pop up.

**Acceptance Criteria:**
- [ ] "Launch Steam quietly" is on from the first start.
- [x] With "Launch Steam quietly" on, Steam starts without its main window before a Steam launch.
- [ ] Verify in the running app.

### Game Settings

#### US-045: Game Settings drawer
**Status:** Verified
**Description:** As a player, I want per-game settings behind the wrench on the art, so that the page stays clean.

**Acceptance Criteria:**
- [ ] The wrench opens a panel on the right edge of the game's art, never over the facts below it; the wrench, a click outside or Escape closes it.
- [ ] Verify in the running app.

#### US-046: Change the executable or launch script
**Status:** Built, unverified
**Description:** As a player, I want to point a game at a different executable or a launch script, so that I can fix or customise how it starts.

**Acceptance Criteria:**
- [x] Launch Options let the player change the executable and set a launch script through a file picker, and reset both.
- [x] Play uses the chosen executable or script.
- [ ] Verify in the running app.

#### US-047: Open the game's folder
**Status:** Built, unverified
**Description:** As a player, I want to open the install folder, so that I can reach mods or saves.

**Acceptance Criteria:**
- [x] "Open Folder" opens the folder in Explorer; a missing folder shows a notice instead of failing silently.
- [ ] Verify in the running app.

#### US-048: Hide and ignore a game
**Status:** Built, unverified
**Description:** As a player, I want to remove something that is not a game, so that it leaves my library and scans stop adding it.

**Acceptance Criteria:**
- [ ] "Hide and ignore" asks "Are you sure?" in place before acting.
- [ ] The game leaves every view and count, and later scans skip it.
- [ ] Verify in the running app.

#### US-049: Restore hidden games
**Status:** Built, unverified
**Description:** As a player, I want to bring back a game I hid, so that a mistake is never permanent.

**Acceptance Criteria:**
- [x] Options shows "Hidden games" (Library page) with a count only while something is hidden; it opens the list in place.
- [x] Restore returns the game to the library with a notice; the row leaves with the last one.
- [ ] Verify in the running app.

### Finding games

#### US-050: Scan the PC
**Status:** Built, unverified
**Description:** As a player, I want Sundown to find all my installed games, so that I do not add them by hand.

**Acceptance Criteria:**
- [x] Scan discovers games from Steam, Epic Games, Battle.net and Riot Games libraries and from a heuristic scan of local drives.
- [x] Known non-game software is filtered out.
- [x] Duplicates across sources are merged into one game (Riot duplicates included).
- [x] A game stands on the shelf as soon as its name and cover are known; its details follow, and no game waits for another. The 40 games of the reference PC are there within 1.5 seconds of a first scan.
- [x] An Epic game counts as installed while an update for it is waiting.
- [x] The games of Epic's new launcher are found like those of the old one. When both name a game, the new one is right.
- [x] A game that the folder search had found and that lies in the folder of an Epic game becomes that Epic game. It keeps its favourite, its dates, its artwork and the player's own start file. One added by hand is never changed.
- [x] Battle.net games are found under their English names, without a sign-in. Editions in one folder are games of their own. Cover, logo and icon are Battle.net's own from this PC; the rest is looked up under the full name of the game. Epic games that are not on Steam show Epic's own cover, hero and logo; the app, its service and components do not show up. What the folder search had found becomes the Battle.net game in the same way.
- [x] A game installed through Epic is in the library even when it is there from Steam as well.
- [x] A later scan asks the network only about folders that changed. On the reference PC it says after a quarter of a second whether there is something new.
- [x] Hero, logo and details of every Steam game arrive, also in an account with 5000 games, without Steam shutting the PC out. Installed games are loaded first, then those played last.
- [x] The interface stays smooth during a scan: while scrolling, 95 of 100 frames come within 6 ms.
- [x] Progress shows in a notice with Added and Processing counts; the library stays usable.
- [x] A scan starts from Find games on the Library page of Options.
- [x] A scan that finds nothing says "No new games found".
- [x] A Steam game is found as soon as its manifest says that every file is there, without waiting for Steam to list it in `libraryfolders.vdf`. (QA SCN-008)
- [x] What a busy server or database left open during a scan is filled in within minutes, without the player doing anything. No game stays without its description or its cover because others were searching at the same time.
- [ ] A game installed after the first scan appears on the next scan, with no restart. (QA SCN-008)
- [ ] A game moved to another folder or library is followed: Steam and Epic through their manifests, a standalone game by the same metadata identity at a new executable. The old entry is updated, not duplicated, and it is installed again. (QA SCN-010)
- [x] Paths and names with Unicode and special characters (`Ü`, `日本語`, `#`, `%`, `&`, `[ ]`) are scanned, looked up and launched like any other. (QA SCN-012)
- [ ] Verify in the running app.

#### US-051: Scan on startup
**Status:** Built, unverified
**Description:** As a player, I want new installs picked up when Sundown starts, so that the library keeps itself up to date.

**Acceptance Criteria:**
- [x] With "Scan on startup" on and onboarding completed, a scan runs in the background after the shelf shows, and again when Sundown comes back from the tray after half an hour or more.
- [x] It takes only what nothing else on the PC needs: a PC under full load is not measurably slower for it. A click on Scan meanwhile makes it run at full speed.
- [ ] It does not run when the library could not be read.
- [ ] Verify in the running app.

#### US-052: Add a game by executable
**Status:** Verified
**Description:** As a player, I want to add a game Sundown missed by choosing its executable, so that any game can be in the library.

**Acceptance Criteria:**
- [x] Add games, in the Library section of Options, opens a file picker and imports the chosen executable.
- [x] A non-game shows "That file is not a game"; a duplicate shows "Already in your library"; an import error shows "Could not add that game".
- [x] The game gets the name and folder a scan would give it, however its program is called; the name of the program is only asked for when nobody knows the folder.
- [ ] Adding a hidden game restores it instead.
- [ ] Verify in the running app.

#### US-053: Metadata and artwork follow the source ladder
**Status:** Built, unverified
**Description:** As a player, I want every game to get good art and facts, so that the library looks complete.

**Acceptance Criteria:**
- [ ] Each field and asset comes from Steam first, then IGDB, then RAWG, then SteamGridDB.
- [ ] Icons rank the game's own local files directly after Steam.
- [x] HowLongToBeat times are fetched where available.
- [x] Missing icons are backfilled in the background; their rows wait as skeletons until the lookup ends.
- [x] Covers and artwork are refreshed silently in the background; only pictures that changed are loaded again.
- [x] A game without a library cover of its own shows Steam's wide picture, on the first day and after every refresh, never the stand-in Steam draws on a blurred backdrop.
- [ ] Covered by tests for each provider with fakes.

### Steam

#### US-060: Steam without a sign-in
**Status:** Built, unverified
**Description:** As a player, I want Sundown to know my Steam games by itself, so that I never connect an account or hand out access to it.

**Acceptance Criteria:**
- [x] Sundown reads which games the account has from Steam's own files. It asks for no password, no code and no permission, and the id of the account never leaves the PC.
- [x] It follows the account that is signed in to Steam, else the one that Steam signs in by itself.
- [x] Tools, demos, soundtracks and add-ons do not show up.
- [x] Files that are missing, damaged, of another account or of a new format take no game away, and neither does a game Steam has not looked up yet.
- [x] The key that earlier versions stored for the sign-in is deleted at the next start.
- [ ] Whoever was connected before keeps every game, favourite, setting and achievement, and nothing is there twice.
- [ ] Verify in the running app with a real account.

#### US-061: The games of the account and its Steam family
**Status:** Built, unverified
**Description:** As a player, I want the games I own on Steam and those my Steam family shares in the library, installed or not, so that the library is everything I can play.

**Acceptance Criteria:**
- [x] Owned games that are not installed are in the library with "Install".
- [x] Games that only the family has are there as well, with Install or Play like any other.
- [x] A family game carries a mark on its cover and on its page, so it never looks like an owned one.
- [x] A family game the player buys loses the mark. One that leaves the family leaves the library, unless it is installed.
- [ ] A new game is there within seconds while Steam runs, otherwise after the next start.
- [x] "Games not installed" on the Steam page of Options switches owned and family games that are not installed off and on. It is on at first.
- [ ] Verify in the running app with a real account.

#### US-062: Achievements
**Status:** Built, unverified
**Description:** As a player, I want to see my achievement progress, so that I know how far I am in a game.

**Acceptance Criteria:**
- [x] The counts come from what Steam keeps on the PC, so they also show with a private profile and for family games.
- [ ] They are read again at every start and every 30 minutes while Sundown runs. A game without such a file keeps its last count.
- [ ] Game Details shows the count with a progress hairline.
- [ ] Verify in the running app.

#### US-063: Another Steam account
**Status:** Built, unverified
**Description:** As a player who shares the PC, I want the library to follow the account that is signed in to Steam, so that it never shows games I cannot play.

**Acceptance Criteria:**
- [ ] The Steam page of Options names the account whose games are shown. Without one it says to sign in to Steam on this PC.
- [x] When another account signs in to Steam, its games take the place of the ones before, with its own achievements.
- [x] When the first account comes back, its games return with the favourites and settings the player gave them.
- [ ] Verify in the running app with a real account.

### Options

#### US-070: Options surface
**Status:** Verified
**Description:** As a player, I want all app settings and the library actions in one calm panel with three clear sections, so that I find them without hunting.

**Acceptance Criteria:**
- [x] Options opens from the window controls as one surface over a scrim. It stays fully inside the window, the open page scrolls, and text keeps its size.
- [x] A rail on its left names three pages, each with an icon: Library (Find games, Add a game, Owned Epic games, Hidden games), Steam (Steam account, Games not installed, Launch Steam quietly) and App (Scan on startup, Close to tray, Start with Windows, Design, Updates, Start over). Options opens on Library.
- [x] Up and Down move between the pages and open them, Right goes into the page. The GitHub link stays visible on every page; the version stands with Updates.
- [x] Every row that does something says so with a verb on its right.
- [x] Toggles: Scan on startup, Owned Epic games, Games not installed, Launch Steam quietly, Close to tray, Start with Windows; each saves at once.
- [x] A click anywhere on a toggle, Design or action row does what its control does, and a click on the control itself does it once.
- [x] Rows keep their places and the surface its size while a question is open.
- [x] The scrim, the close button and Escape close it; the GitHub link opens the project page.
- [ ] Every control in Options is clicked by a UI test on the real window.
- [ ] Verify in the running app.

#### US-071: Choose a design
**Status:** Verified
**Description:** As a player, I want to choose between the quiet Classic design and the Warm one, so that the app looks the way I like.

**Acceptance Criteria:**
- [x] Options shows both designs as small pictures of the player's own shelf; a click recolours the whole app at once, without a restart. Classic is the default.
- [ ] The choice is saved and applied before the first frame at the next launch.
- [x] Classic is near-black grey with one accent, a calm orange-red, on what is active or comes next; the favourite gold stays.
- [ ] Onboarding and the startup overlay look right in both designs.
- [ ] Verify in the running app.

#### US-072: Check for updates
**Status:** Built, unverified
**Description:** As a player, I want Sundown to update itself, so that I always have the latest version without reinstalling.

**Acceptance Criteria:**
- [x] Updates are checked and downloaded through Velopack; "Check" beside Updates does it on demand and, in a build that is not installed, does nothing worse than say so.
- [ ] A ready update shows a notice with an action that applies it and restarts.
- [x] "Sundown is up to date" and "Update failed" are shown as notices.
- [x] Version 0.8.0 updates to the native app through the same feed. (`scripts/try-package.ps1`)
- [ ] Verify with a packaged build against a test release feed.

#### US-073: Reset Sundown
**Status:** Built, unverified
**Description:** As a player, I want to wipe Sundown back to a clean state, so that I can start over.

**Acceptance Criteria:**
- [x] "Start over" asks "Reset Sundown?" and names what is removed (library, artwork, settings, logs) and that the games stay installed.
- [x] Cancel closes only the question; Escape closes the question first and Options second; a click outside is not an answer. Nothing is deleted until Reset is pressed.
- [x] The keyboard lands on Cancel when the question opens and returns to the Reset row when it closes.
- [x] A search that is running ends before anything is deleted.
- [x] When another program holds one of the files, the reset stops and the library is still there.
- [x] A notice then says so, the library comes back on screen, and Sundown goes on.
- [x] The reset happens in the open window: names and covers leave one after another, the sidebar slides out, and once everything is deleted the greeting of a first start comes in.
- [x] With Windows animations off nothing moves: the window is empty until the greeting.
- [x] Sundown does not restart, and the close button does nothing while data is being deleted.
- [x] Afterwards nothing is left in memory either (games, pictures, design), and search works at once.
- [x] Uninstalling through Velopack deletes the app data too.
- [x] Verify in the running app against a copy of the data folder.

#### US-074: Developer tools
**Status:** Verified
**Description:** As the developer, I want debug tools in debug builds only, so that players never see them.

**Acceptance Criteria:**
- [x] A Debug section (Debug data, Refresh covers, Check IDs, Start Steam silent) appears only in debug builds.
- [ ] Debug builds close the window outright, with no tray and no close question.

### Window and system

#### US-080: A Windows window
**Status:** Verified
**Description:** As a player, I want Sundown to behave like any Windows window, so that snapping, dragging and maximising just work.

**Acceptance Criteria:**
- [x] Options, minimize, maximize and close share one round plate at the top right that covers pass beneath; close turns to the accent. The corner of the window still closes, and maximize offers Snap Layouts.
- [x] The caption strip drags the window, double-click maximises, and the system menu works.
- [x] There is one Sundown per library, however quickly it is started again.
- [ ] Starting it again brings the running one to the front, also out of the tray, when it is minimized, and when it runs as administrator.
- [ ] Verify in the running app.

#### US-081: The window remembers its place
**Status:** Verified
**Description:** As a player, I want Sundown to open where I left it, so that I do not resize it every time.

**Acceptance Criteria:**
- [x] Position, size and maximised state are saved and restored, validated against the screens that still exist, also when Windows shuts down while Sundown is open or in the tray.
- [ ] The window does not grow by its frame on each launch.

#### US-082: Close to tray
**Status:** Built, unverified
**Description:** As a player, I want to keep Sundown running in the tray when I close the window, so that it is ready when I come back.

**Acceptance Criteria:**
- [ ] The first close asks "Keep Sundown open?" with "Keep open" and "Close"; Escape dismisses the question.
- [x] The answer is saved and changeable in Options (Close to tray).
- [x] While Sundown runs, its icon is in the tray, also with the window open and with Close to tray off; there is never a second one.
- [x] With Close to tray off, the close button quits Sundown and the icon goes with it.
- [x] "Open Sundown" at the icon brings the window to the front, out of the tray or not, and "Quit" ends Sundown.
- [ ] Verify in the running app.

#### US-083: Running as administrator is flagged
**Status:** Built, unverified
**Description:** As a player who started Sundown elevated, I want to be told some features may not work, so that odd behaviour is explained.

**Acceptance Criteria:**
- [x] When elevated, a notice says "Running as Administrator" with "Some features may not work correctly."

#### US-084: Start with Windows
**Status:** Built, unverified
**Description:** As a player, I want Sundown to start with Windows without my noticing, so that my library is up to date when I open it.

**Acceptance Criteria:**
- [x] "Start with Windows" in Options is off until the player switches it on. It shows what is true, also when the Task Manager switched it off.
- [x] Sundown then is an icon in the tray and nothing else: no window, under 5 MB of memory, no processor time.
- [x] The search at the start waits until the PC has little to do and no game fills the screen.
- [x] Opening Sundown, from the tray or by its shortcut, brings its window to the front as fast as a normal start, also in the middle of that search.
- [x] When Windows restarts its taskbar, the icon comes back.
- [x] Reset and uninstalling take Sundown out of the start of Windows.
- [ ] Verify after signing in to Windows on a real PC.

### Notices

#### US-090: Notices report background work
**Status:** Verified
**Description:** As a player, I want to see what Sundown is doing and how far along it is, and nothing more, so that I am informed without being interrupted.

**Acceptance Criteria:**
- [ ] Notices stack from the bottom right, newest on top, and never block the library.
- [x] A working notice shows one activity and one progress value, never an internal stage.
- [x] A scan says "Looking for games" while it searches and "Adding games" with a percentage once there are games to add; the percentage never moves back. (QA UI-007)
- [x] Every failure notice says what happened and what the player can do next, in plain words, and never shows an exception text. This covers Update failed, Library could not be read, Scan failed, a game that could not be added, a folder that could not be opened, and each reason a scan lists for a game. (QA UI-008)
- [ ] A result can be dismissed; a notice with details can expand them.
- [ ] Notices sit above Options but take no clicks while a modal is open.
- [ ] Verify in the running app.

#### US-091: Whole-library work locks the controls it would race with
**Status:** Verified
**Description:** As a player, I want controls that would interfere with a running library job to be disabled, so that nothing runs twice or conflicts.

**Acceptance Criteria:**
- [x] While refresh covers or add-by-executable runs, search, the list, Add and Scan (in Options) and Options' maintenance actions are disabled, not queued.

### Data safety and technical

#### US-100: The library is never lost
**Status:** Built, unverified
**Description:** As a player, I want my library saved safely, so that a crash or power cut cannot destroy it.

**Acceptance Criteria:**
- [x] `library.json`, `settings.json` and `scan-cache.json` are written with a `.bak` copy kept beside them.
- [x] A failed write never leaves a truncated main file.
- [x] Covered by tests in a temp folder.

#### US-101: One place decides where data lives
**Status:** Verified
**Description:** As the developer, I want every app data path to come from one place, so that storage can be redirected and audited.

**Acceptance Criteria:**
- [x] A new installation keeps its data in `%LOCALAPPDATA%\Sundown Library`; one from before 0.10.0 stays in `%LOCALAPPDATA%\Codec Game Library`. In the C# core all paths resolve through `AppDataPaths.Root`.
- [x] No code builds an app data path any other way.

#### US-102: Tests never touch real data
**Status:** Verified
**Description:** As the developer, I want tests to be unable to reach the real library, so that running them can never damage a player's data.

**Acceptance Criteria:**
- [x] `Codec.Tests` redirects `AppDataPaths.Root` to a temp folder before any test runs.
- [x] `AppDataPaths.Root` throws in a test host when no redirect is set.
- [x] All tests pass (434 at the time of writing).

#### US-103: Crashes are logged
**Status:** Built, unverified
**Description:** As the developer, I want unhandled errors written to a log, so that a silent disappearance can be diagnosed.

**Acceptance Criteria:**
- [ ] Unhandled, unobserved-task and dispatcher exceptions are appended to `crash.log` in the data folder.
- [ ] A crash during XAML loading before the dispatcher runs is also logged.

#### US-104: Numbers and dates in English format
**Status:** Verified
**Description:** As a player on a non-English system, I want numbers and dates shown in English format, so that they match the English text.

**Acceptance Criteria:**
- [ ] Formatting uses en-US whatever the system's regional settings ("$6.99", not "$6,99").

### Performance

#### US-110: Images decode at their drawn size
**Status:** Verified
**Description:** As a player with a large library, I want images to cost only what they show, so that scrolling stays fast and memory low.

**Acceptance Criteria:**
- [ ] Images decode to their drawn width times render scaling times 1.06, and re-decode 150 ms after a resize settles.
- [ ] A recycled card drops its previous image at once.

#### US-111: Smooth scrolling
**Status:** Built, unverified
**Description:** As a player, I want the shelf to scroll without stutter, so that browsing a big library feels fluid.

**Acceptance Criteria:**
- [ ] Scrolling a library of 300+ games in a Release build without a debugger keeps every frame under 16 ms.
- [ ] A notch of the wheel starts softly, goes half a row and rolls out within a second; quick notches add up and reach further.
- [ ] The scroll goes on when the cover it began on has left the shelf, and lands softly at either end.
- [x] A single notch the wrong way, as many wheels report while they turn, does not turn the scroll around.
- [ ] A press stops it and hits what is under the pointer. With Windows' animations off the shelf moves at once.
- [ ] Verify in the running app.

#### US-112: Memory stays modest
**Status:** Built, unverified
**Description:** As a player, I want Sundown to use little memory, so that it can stay open beside a game.

**Acceptance Criteria:**
- [ ] Working set with a 300+ game library stays at or under 450 MB after the startup work is done (measured 370 MB on 2026-12-04, 421 MB on 2026-12-06).

### Design rules

#### US-120: One icon language
**Status:** Verified
**Description:** As a player, I want icons that look like one family, so that the app reads as one product.

**Acceptance Criteria:**
- [x] Icons are Lucide outline at stroke 1.75; brand marks (Steam, GitHub) come from Simple Icons; no Unicode symbols or emoji as icons.

#### US-121: Motion follows the contract
**Status:** Verified
**Description:** As a player, I want motion that is quick and calm, so that the app feels responsive without showing off.

**Acceptance Criteria:**
- [ ] Every coming and going uses `Reveal` with `CodecEase`; nothing bounces.
- [ ] Endless animations pause when unseen; lists never animate per row.
- [ ] Timings match the motion table in `design-system.md`.

#### US-122: Closing a surface keeps its data
**Status:** Verified
**Description:** As a player, I want panels to fade out showing what they showed, so that nothing flickers empty on the way out.

**Acceptance Criteria:**
- [ ] Closing Details, Game Settings, an overlay, Settings, a notice or the hidden list flips only its open flag; its data stays until the next open.

#### US-123: Destructive actions confirm in place
**Status:** Verified
**Description:** As a player, I want every destructive action to ask first, so that one stray click cannot delete anything.

**Acceptance Criteria:**
- [ ] Hide and ignore and Reset Sundown each require an in-app confirmation, and light dismiss never answers it.

#### US-124: The keyboard reaches everything
**Status:** Built, unverified
**Description:** As a player, I want to use Sundown without a mouse, so that every action is within reach of the keyboard.

**Acceptance Criteria:**
- [ ] Tab reaches every control and Enter or Space operates it: covers, rail rows, the choices in the search, chips, Options and the overlays.
- [ ] The arrow keys move between controls, so the shelf and the rail can be walked without Tab.
- [ ] Every focusable control draws Sundown's own ring for keyboard focus and never for a click.
- [ ] Escape steps back one layer; in the search box it clears the text first and then hands the keyboard back.
- [ ] The Menu key or Shift+F10 opens the game menu on a focused cover or rail row, since favouriting has no other way in.
- [ ] Opening Options or an overlay puts focus inside it, and closing it returns focus to where it came from.
- [ ] Verify in the running app with the keyboard only. (QA UI-010)

### Website

The website lives in `website/` and presents the app under its new name, Sundown. Its tests are in `website/tests` and carry the story in their name.

#### US-130: The first screen says what Sundown is
**Status:** Verified
**Description:** As a visitor, I want to know at once what Sundown is, so that I can decide whether to stay.

**Acceptance Criteria:**
- [x] The page has one main heading: the name and "One library to rule them all".
- [x] The name stands on the screen once: the header with the small name and the links appears only when the large name has set.
- [x] At any place on the page at most one download button is in view; the one in the header steps in when the large one is gone.
- [x] Headline and sentence stand centred in the free sky, a little above its middle, on every screen size.
- [x] What it is, that it is free, that it runs on Windows, and the download are visible without scrolling, on a desktop and on a phone.

#### US-131: The sun sets behind the mountains
**Status:** Verified
**Description:** As a visitor, I want an opening I remember, so that I recognise Sundown again.

**Acceptance Criteria:**
- [x] The o in the name is the sun. It goes down behind the mountains of a painted valley as the page scrolls, the other letters follow, and it becomes night; only the lantern beside the red panda stays lit.
- [x] Nothing of the painted sky lies in front of the sun.
- [x] At the end of the page the valley stands free above the footer and fades into it without an edge.
- [x] Without the pictures the page is complete.

#### US-132: Download
**Status:** Verified
**Description:** As a visitor, I want to download Sundown and know what I get, so that nothing surprises me.

**Acceptance Criteria:**
- [x] Under the pointer fireflies rise from the button and its icon glows; a click answers at once that the download starts.
- [x] Every download link leads to the installer of the latest release.
- [x] The page names version and size, and the old name appears nowhere.

#### US-133: Run a search on the page
**Status:** Verified
**Description:** As a visitor, I want to see how fast a search is, so that I do not have to believe a number.

**Acceptance Criteria:**
- [x] A button replays a first search at its measured speed: 40 games in 1.2 s, half of them after 0.1 s, beside 0.8.0 with 17 s.
- [x] Each clock stops at its own time, and the search can be run again at any moment.

#### US-134: Features with icons of their own
**Status:** Verified
**Description:** As a visitor, I want to see what Sundown does at a glance, so that I need not read much.

**Acceptance Criteria:**
- [x] Six features, only what is built, each with an icon drawn for Sundown.
- [x] An icon moves once when it comes into view, and again under the pointer.

#### US-135: Questions
**Status:** Verified
**Description:** As a visitor, I want my doubts answered, so that I can download without asking around.

**Acceptance Criteria:**
- [x] Launchers, price, account, Playnite, data and systems are answered.
- [x] Each question opens and closes with the keyboard; the answers are in the HTML also while closed.

#### US-136: Search engines read everything
**Status:** Verified
**Description:** As somebody looking for a game launcher, I want to find Sundown in a search, so that I learn it exists.

**Acceptance Criteria:**
- [x] The complete text is in the delivered HTML.
- [x] Title up to 60 and description up to 155 characters, canonical address, structured data for the released version, sitemap, robots.txt, llms.txt and a preview picture.
- [x] The page for unknown addresses is not indexed.

#### US-137: The page is quick and open to everybody
**Status:** Verified
**Description:** As a visitor on any device, I want the page to work well, so that it proves what it promises.

**Acceptance Criteria:**
- [x] Lighthouse on a phone: at least 90 for performance, 100 for accessibility, best practices and search.
- [x] No accessibility violations, no sideways scrolling, no errors in the console.
- [x] On a phone the sections are reached through a menu.

#### US-138: The page rests as well
**Status:** Verified
**Description:** As a visitor, I want the page to leave my PC alone, so that it behaves like the app.

**Acceptance Criteria:**
- [x] Once the opening has played, nothing on the page moves until the visitor scrolls, points or clicks.

#### US-139: The website keeps its layers apart
**Status:** Verified
**Description:** As a developer, I want rules and facts separate from their display, so that both can change alone.

**Acceptance Criteria:**
- [x] Each topic has its own folder with `domain` and `ui`, and `infrastructure` where something outside is involved; the domain imports neither of the others nor a library.

## 5. Functional requirements

- FR-1: Sundown must find games from Steam, Epic Games, Battle.net and Riot Games libraries, from a heuristic scan of local drives, and from executables chosen by the player.
- FR-2: Sundown must merge the same game found through several sources into one library entry.
- FR-3: Sundown must store the library, settings and scan cache as JSON in `%LOCALAPPDATA%\Sundown Library` (`Codec Game Library` for installations from before 0.10.0), each with a backup copy.
- FR-4: Sundown must take every metadata field and asset from the source ladder Steam, IGDB, RAWG, SteamGridDB, with a game's own local icon files directly after Steam for icons.
- FR-5: Sundown must show installed games as a cover grid with favourites first, let a search or one of its choices fill the grid instead, and show the play history in the rail.
- FR-6: The history must contain only games with a last-played time, newest first, grouped by time.
- FR-7: Sundown must launch a game through its platform's URI or program, its executable or the player's launch script, and must request installs from Steam for uninstalled Steam games and uninstalls for installed ones.
- FR-8: Sundown must record the last-played time on every launch it starts and take Steam's play history from its files.
- FR-9: Sundown must read the games of the Steam account and its family, and the achievements, from Steam's files on the PC, without a sign-in and without sending the id of the account anywhere.
- FR-10: Sundown must let the player hide a game from all views and scans and restore it from Options.
- FR-11: Sundown must report background work through notices with one activity and one progress value.
- FR-12: Sundown must ask for confirmation in the app before hiding a game or resetting.
- FR-13: Sundown must offer two colour-only designs, Classic and Warm, switchable live and saved in settings.
- FR-14: Sundown must save and restore window placement, rail width, design and the Options toggles.
- FR-15: Sundown must update itself through Velopack and remove its data on uninstall.
- FR-16: Debug builds must show the Debug tools and close without the tray question; release builds must not show them.
- FR-17: All user-facing text must be English, with "." as the decimal separator.

## 6. Non-goals

- No other operating system: Sundown is Windows-only.
- No store, purchasing or social features; Sundown launches through existing launchers and does not replace them.
- No sign-in to Steam or any other launcher.
- No Electron, Tauri or other web UI; any other UI would be a sidecar on the C# core.
- No Mica or translucent window.
- No full-screen scan overlay after onboarding; later scans report in notices.
- No titles under covers, no Continue hero, no "not installed only" view.
- No cloud sync or accounts of Sundown's own.

## 7. Design considerations

`design-system.md` holds every visual and motion rule; stories here refer to it rather than repeat it. The approved references set the direction; the sleeping red panda is the single brand illustration.

## 8. Technical considerations

- Rust for the window, the renderer and the library; TypeScript, Preact and Tailwind for the interface; the C# core on .NET 10 as a native program with SteamKit2 for Steam; Velopack for install and updates. See `architecture.md`.
- `Codec.Core` stays free of UI-framework types.
- Runtime checks use the `PrintWindow` harness without stealing focus.

## 9. Success metrics

- Every story is Verified before the Avalonia branch is merged and released.
- No reported stutter at startup or while hovering and scrolling in a Release build (US-002, US-022, US-111).
- Working set under 450 MB with a 300+ game library (US-112).
- All tests pass, and none can reach real data.

## 9a. QA report of 2026-12-06

QA tested build v0.9.0 (commit `d19a2d4`) and recorded seven FAILs. Each is a criterion above and an automated test tagged `QA`:

| QA ID | Case | Story |
| --- | --- | --- |
| SCN-008 | A newly installed game is not found | US-050 |
| SCN-010 | A moved game's new path is not processed | US-050 |
| SCN-012 | Unicode and special characters in paths | US-050 |
| LIB-009 | Invalid game path gives no clear message | US-040 |
| UI-007 | Scan progress is not understandable | US-090 |
| UI-008 | Error messages are not actionable | US-090 |
| UI-010 | Keyboard navigation | US-124 |

Every case of the QA catalogue maps to a story. `QA` means a test tagged `Trait("QA", id)`, `Story` means the story's own tests cover it, `Manual` means it needs a real machine, account or installer.

| QA ID | Story | Check |
| --- | --- | --- |
| SMK-001 | US-001 | Story |
| SMK-002 | US-080 | Manual |
| SMK-003 | US-050 | Story |
| SMK-004 | US-010 | Story |
| SMK-005 | US-001 | Manual |
| SCN-001 | US-050 | Story |
| SCN-002 | US-050 | Story |
| SCN-003 | US-050 | Story |
| SCN-004 | US-050 | Story |
| SCN-005 | US-050 | Story |
| SCN-006 | US-050 | Story |
| SCN-007 | US-050 | Story |
| SCN-008 | US-050 | QA |
| SCN-009 | US-050 | Story |
| SCN-010 | US-050 | QA |
| SCN-011 | US-050 | Story |
| SCN-012 | US-050 | QA |
| SCN-013 | US-050 | Story |
| LIB-001 | US-030 | Story |
| LIB-002 | US-023 | Story |
| LIB-003 | US-015 | Story |
| LIB-004 | US-013 | Story |
| LIB-005 | US-010 | Story |
| LIB-006 | US-040 | Story |
| LIB-007 | US-042 | Story |
| LIB-008 | US-100 | Story |
| LIB-009 | US-040 | QA |
| NEG-001 | US-053 | Story |
| NEG-002 | US-050 | Story |
| NEG-003 | US-050 | Story |
| NEG-004 | US-050 | Story |
| NEG-005 | US-100 | Story |
| NEG-006 | US-100 | Story |
| NEG-007 | US-050 | Manual |
| NEG-008 | US-050 | Story |
| PRF-001 | US-002 | Manual |
| PRF-002 | US-002 | Manual |
| PRF-003 | US-050 | Manual |
| PRF-004 | US-050 | Manual |
| PRF-005 | US-050 | Manual |
| PRF-006 | US-050 | Manual |
| PRF-007 | US-050 | Manual |
| PRF-008 | US-091 | Story |
| SEC-001 | US-083 | Story |
| SEC-002 | US-083 | Manual |
| SEC-003 | US-103 | Story |
| UI-001 | US-080 | Story |
| UI-002 | US-010 | QA |
| UI-003 | US-010 | Manual |
| UI-004 | US-010 | Manual |
| UI-005 | US-010 | QA |
| UI-006 | US-010 | QA |
| UI-007 | US-090 | QA |
| UI-008 | US-090 | QA |
| UI-009 | US-003 | Story |
| UI-010 | US-124 | QA |
| CMP-001 | US-072 | Manual |
| CMP-002 | US-072 | Manual |

QA's retest is what moves these stories to Verified. Recall was 70.59 percent (60 of 85 supported games); the unlisted-manifest fix under SCN-008 is the likely main cause, and the next scan on the same machine measures it.

## 10. Open questions

- Does the startup and rail-hover stutter stay away in a Release build started without a debugger (US-002, US-022)?
- Should the context menu also carry "Hide and ignore" later?
