# Sundown Design System

Sundown is a minimalistic, focused and design-driven Windows desktop application.

## Philosophy

- Less is more, in every notice, every part of the UI and every piece of feedback. The point is not to give the user all the information there is, but as little as they need: what the app is doing and how far along it is. That is the sweet spot where the user knows without being overwhelmed.
- Be deliberate about what is shown and what is not, so the app stays as clean and minimal as possible.
- The look is modern and custom, not stock Windows UI. Sundown should feel like a clean modern application, not a classic Microsoft one.
- Icons are quicker to understand than text, so use them to cut text, but keep the balance: not everything an icon, not everything text. The page of Options about Steam carries the Steam icon so nobody has to read it; an explanation of what a switch does can say "Steam" in words.
- UI text is English: English wording and "." as the decimal separator.

The reference (an 1800 px frame) set the direction; Sundown ships a 1280x760 window, so the reference is read as proportions, not pixels. Space scales by about 0.72, display type near 0.72, and body type barely moves, because 13 px is 13 px at any width. The values below are the ones the code depends on. `ui/src/app.css` is the source of truth when they drift.

## Visual language

## Designs

Sundown ships two designs and a design changes colours only: no layout, type, radius or motion differs. Each is a block of colour tokens at the top of `ui/src/app.css`: the root values are Classic, the default, and `[data-design="codec"]` is Warm. The choice is made in Options, which saves the name in `settings.json` (`Theme`). Every colour class follows the tokens, so a new colour is a token in both blocks; never a hex in a component. The only fixed colours are constants that belong to no design: the favourite gold and black shadows. Work is designed and checked in Classic first.

- **Classic**: near-black grey and one accent, so the covers bring the colour and Sundown is still known without its name. Canvas `#1E1E20`, surface `#242427`, raised `#2B2B2E`, rail `#17171A`, white text, muted `#949398`. The accent is a calm orange-red from Shrimp's fur, `#D95F43`, with dark `#1F0D08` label text; it marks what is active, when something was played, and the next step. Small labels on a card take its lighter step `#E4745A`; behind the marked action of Game Settings it lies as a 16 % wash, and nowhere else as a surface. Danger is a muted red, deeper than the accent so it is not taken for it: `#B0433F` fills a button, with a light label, and its lighter step `#D96C66` is for text and icons. Washes and lines are white alpha. Gold belongs to the favourite star and to warnings, nothing else.
- **Warm**: the palette below. Code and `settings.json` call it `Codec`.

The name has a colour of its own: wherever a text in the app says "Sundown", the word is a light peach, the evening sun (`#F2B88A`, in Warm `#FFBD80`), and on an accent button its dark step. Size, weight and the rest of the sentence stay. It is not the accent and marks nothing that can be clicked. `ui/src/name.ts` tints every text the interface draws, so no text does it by hand; what it shows about a game, such as its title or description, is marked `data-own` and stays as it is, as do texts Windows draws.

The palette values in the next section, and in the colour table under Tokens, are those of Warm.

- Background: `#1C1A17`
- Primary action: `#E76C2B`
- Favorite and warning accent: `#D4A832`
- Secondary accent: `#C4956A`
- Primary text: `#F3EDC9`
- Muted text: `#9E8E78`
- Typeface: Nunito, one face for everything from the wordmark to a caption. Weight carries hierarchy before size; Sundown uses 500, 600 and 700 only.
- Corners come from one scale by role, never ad hoc (see Tokens). Fully round only for genuinely circular actions, the Play pills, toggles and the scroll thumb.
- Separation: warm alpha lines over whatever sits beneath them, `#17F3EDC9` for structure and `#0EF3EDC9` for rows, used only where tone and space do not already separate.
- Interaction washes: `#14F3EDC9` on hover and `#1FF3EDC9` on press. Quiet is the goal, invisible is not: below roughly 5 percent alpha a hover measures the same as rest on a near-black surface and the app reads as broken rather than as restrained.

## Tokens

### Type

| Role                       | Size | Weight    | Notes                       |
| -------------------------- | ---- | --------- | --------------------------- |
| Hero title (no logo)       | 56   | 700       | line height 67 (descenders need room; the game-name stand-in is 42 on 50) |
| Onboarding title           | 48   | 700       | line height 58              |
| Onboarding subtitle        | 24   | 700       |                             |
| Screen title               | 26   | 700       |                             |
| Empty title                | 24   | 700       |                             |
| Wordmark, pop-up title     | 18   | 700       | line height 24              |
| Heading                    | 16   | 700       |                             |
| Blurb                      | 15   | 500       | line height 25, `#E6F3EDC9` |
| Body, rail row             | 13.5 | 500 / 600 | body line height 21         |
| Meta value                 | 13   | 500       |                             |
| Factline                   | 12.5 | 500       | muted, tracking +0.25       |
| Button, chip               | 12.5 | 600       |                             |
| Caption, meta label, count | 12   | 500       | muted; count at 0.8 opacity |

Display tracking is -0.015 em, written in pixels for each size (18 → -0.27, 56 → -0.84). A new display size needs its own value.

### Colour beyond the palette

| Token                    | Value                                                      | Use                                                                                |
| ------------------------ | ---------------------------------------------------------- | ---------------------------------------------------------------------------------- |
| Surface / raised / hover | `#24211E` / `#292622` / `#2B2722`                          | cards, popups, filled fields                                                       |
| Primary hover / pressed  | `#F07A37` / `#CF5920`                                      | the filled Play pill                                                               |
| Text disabled            | `#62584B`                                                  |                                                                                    |
| Line strong              | `#2EF3EDC9`                                                | hovered borders                                                                    |
| On-art line              | `#29F3EDC9`                                                | borders drawn over artwork                                                         |
| Sink                     | `#38000000`                                                | darker wells                                                                       |
| Selected wash            | `#1CF3EDC9`                                                | chosen menu row                                                                    |
| Primary washes           | hover `#12E76C2B`, press `#1AE76C2B`, selected `#2BE76C2B` | the rail rows, Add, checked chips                                                  |
| Primary lines            | `#52E76C2B`, hover `#99E76C2B`                             | Add and checked chip borders; focus ring                                           |
| Field lines              | `#3E3830`, hover `#5E5346`                                 | filled fields draw a solid edge, an alpha line over their own fill reads too faint |
| Scroll thumb             | `#26F3EDC9`, hover `#3DF3EDC9`, drag `#52F3EDC9`           |                                                                                    |
| Scrim                    | `#B8141311`                                                | overlay backdrops                                                                  |
| Skeleton                 | `#17F3EDC9`, on art `#29F3EDC9`                            |                                                                                    |
| Text selection           | `#59595F`                                                  | behind selected text, in both designs                                              |

### Shape and size

- Radii: small 6 (chips, tags, menu items, small buttons), medium 10 (fields, cards, covers, popups), large 14 (panels, dialogs, overlays), pill 999. A shape inside a 1 px border takes one less (medium inset 9). A side flush against an edge stays 0.
- Window 1280x760 by default, minimum 980x620. The window controls are a round plate 32 high (`--chrome`), 10 px from the top and 12 px from the side; each button is 30 wide with a 28 px circle and a 15 px glyph (11 for maximize).
- Rail 240 at first and always there. Its right edge can be dragged from 200 to 400, but the page beside it keeps at least 740. Rail rows and their headings are 32 high, icons 20. Icons are Lucide, outline only, stroke 1.75.
- Buttons: minimum height 30, padding 12,6; ghost 30 high, padding 10,5,10,6. Details Play 116x44 minimum at 15 px, round Play on a cover 40; icon ghost 36. Back, both Plays and the rail toggle of the closed rail stand on the same dark plate as the window controls; the wrench on the details art is its larger sibling: 36x36 with an 18 px icon in the text colour at 80% opacity.
- Library inset 32 at the sides and at the foot, 54 at the top. The first heading (16, 700) stands on the centre line of the search and the window controls, so the top line is used and nothing above the shelf is empty. The scroller spans the whole window, so covers pass beneath the controls. Covers are 2:3 with a fixed 24 px gap around a target of 204, or 148 below the row of larger ones: the column count comes from the target, the width fills the row. 68 px lie between the two groups, so a hovered cover never touches the heading.
- Notice cards 320 wide, padding 16,12, 8 apart.
- Details: art on the upper three fifths, facts on the lower two. Layout classes by the width of the facts pane: comfortable from 900, compact from 680, tight below that or at a page height of 700 or less, where the side column drops below the copy. Fact type and platform icons scale continuously across 520 to 1180 px. The logo box is `clamp(width × 0.14, 140, 240)` high with an inset of `clamp(width × 0.03, 20, 64)`. Game Settings is 300 to 420 wide (a quarter of the page).

### Icons

- Icons come only from Lucide, outline only. Brand marks (Steam and the like) come from Simple Icons, drawn as Paths. No Unicode symbols or emoji as icons, in markup or in strings built in code; arrows, check marks and bullets are Lucide icons.
- Icons identify sections and actions where they save reading: a section selector, a button that starts something, a menu item. The rows of a list do not each carry an icon; text leads there.
- One stroke throughout: 1.75. An icon next to text takes the text's colour and sits after or before the label with a 6 to 8 px gap.

## Window rules

- The window behaves like a Windows window and looks like Sundown. Options, minimize, maximize and close
  share one round plate at the top right; close turns to the accent under the pointer. What is drawn is
  small, what answers is not: every button reaches up to the edge, and the single corner pixel of a
  maximized window must still be Close.
- Elements along the top edge carry `data-window` (`drag`, `page` or `maximize`), and `shell/src/frame.rs`
  answers the OS with it. That gives Sundown dragging, double-click to maximize, the system menu and the
  Snap Layouts flyout without handlers of its own.
- Anything in the top strip that is not a control drags the window, including the rail header.
- The window remembers where it was left: position, size and maximized state, validated against
  the screens that still exist.
- DWM rounds the corners and draws a frame colour that disappears against a dark desktop.
- Sundown stays opaque. Mica was measured and rejected: at a tint that preserves the palette it is
  invisible, and at one where it reads it turns the rail and caption neutral grey.

## Layout rules

- Options is the app in small: a rail of pages on the left (184 wide, on `surface`) and the open page beside it, 680x528 in all, and never taller than the window less 32 px above and below; then the page scrolls. The rail names the pages the way the game list names games, with the same marker, and ends with the GitHub link. Its pages are Library (Find games, Add a game, Owned Epic games, Hidden games), Steam (Steam account, Games not installed, Launch Steam quietly) and App (Scan on startup, Close to tray, Start with Windows, Design, Updates, Start over). What does not apply is absent, not disabled: Owned Epic games exists only once the library has an Epic game, Hidden games only while something is hidden. Options opens on Library.
- A design is chosen by its picture, not by its name: each is the player's own first covers in a small Sundown wearing those colours. It is the one ornament in Options.
- Game Settings is a panel on the game's art and never leaves it: flush with the right edge, below the window controls, with one gap above and below. It keeps its own card, its labels in the accent and its actions at the foot, and asks "Are you sure?" over them.
- The sidebar holds the search and the play history, nothing else: no wordmark (the taskbar names the app), no second list of all games, no mascot, no Options. The history is grouped by time under headings in the accent and ends with "Never played", so every game is in it; "Downloads" stands above it only while something is being installed or waits to be played for the first time since; rows carry the game's icon, never a shrunken cover, and long names truncate. A game that is not installed is muted. A favorited game carries a star in its row, and the rail marks the current game however it was opened.
- Game Details artwork reaches the top edge of the window and the caption strip sits on the picture. Where a game has a logo, the logo is the title; the name is not repeated as text beneath it. While the logo loads the name holds its place on the logo's skeleton. With no logo, or one that failed, the name stands in a shade rather than on a label: a canvas-colour gradient that starts at the art's left edge, runs out to the right and is gone a little past the end of the name, with a soft vertical falloff so it has no edge or corner. The name is set at 42px (`hero-name`, page-title at 75%) and the shade bleeds out through negative margins, so nothing shifts when it goes.
- The two halves of Game Details come from the page's own height, so nothing below the art moves when it arrives. The art is anchored to its foot and fills the band; a hero that cannot load gives way to the cover.
- The top edge is one line: search over the sidebar, the heading of the shelf, and the window controls with Options on the far right. All of it shares a centre line at 26 px. The window controls lie above dialogs too and stay bright and usable; the gear then closes Options. Back floats over the artwork at the left on its own plate. The gear means the app and nothing else. A game's own settings open with a wrench, which sits on the art because it belongs to the game and not to the window.
- A scrim in the canvas colour runs along the top of the details art, under the window controls, 64 px tall fading to nothing. Its strength follows the art: the average luminance of the top 14 percent of the picture is measured once per image (off the UI thread, cached by source) and mapped from 0.22 to 0.62 onto 0 to 0.85 opacity, so dark art gets none and bright art enough for the icons to read. It animates over 220 ms.
- A round glow in the canvas colour sits in the bottom-right corner of the details art, under the wrench: 160 px across, opaque at the corner and fading to nothing. It uses the same curve (0.22 to 0.62 onto 0 to 0.9 opacity) on the average luminance of the picture's bottom-right corner (right 12 percent, bottom 30 percent of the image, an approximation since the art is cropped to the band). Both regions come from one decode in `ArtLuminance`, with the same cache, stale-result guard and 220 ms animation.
- The edge of the sidebar shows itself only when it is needed: a grey line and the resize pointer under the mouse, the accent while it is dragged or has the keyboard. A double click brings the usual width back, Left and Right move it by 16.
- Library covers are the content. Never render titles beneath them and never add a Continue hero: what was played last is in the rail, and the large row is for what was never played. Under the pointer a cover shows one short fact and a round button that starts it; a choice that orders by something shows that on every cover. An uninstalled game's cover rests in greyscale and takes its colour back under the pointer. Wide artwork is letterboxed whole on the flat card surface, never cropped and never given a blurred backdrop.
- A game of the Steam family says that it is not the player's own: a round sign with two people in the top left corner of its cover, and the same sign with "Steam family" beside Play on its page. Both stand on the dark plate of the facts on covers, never in the accent, since the mark informs and does nothing. An owned game carries none.
- The shelf only calls a game "Not played yet" when Sundown knows it. Steam reports its own sessions; for every other source Sundown knows only what it started, so those games stay out of that row. The sidebar has to name every game, so there they stand under "Never played" until Sundown starts them. No installed game shows "None installed! Wow, do you even need me?", a search or choice without a result "Nothing found".
- Favouriting is right-click only. A cover or a rail row opens Sundown's context menu at the pointer, a Menu as described under Pop-ups with icon and label in each row: Play or Install, Open folder, then the favourite, and Uninstall last, away from Play. What cannot do anything for this game is absent. There is one menu, owned by the window; it never opens under a modal surface, and a right-click on a rail row opens it rather than collapsing the rail.
- Nothing that filters or orders stands in view. What is needed now and then waits in the search: a click into the empty field opens the choices and the sources, one can be active, and it stands in the field as a chip until it is taken away. The search field draws no border, hover and focus lift its fill. Sundown shows no count of games.
- Game Details keeps the information order of the WinUI page: hero actions, summary facts, metadata and description, taxonomy, then platforms, media and links. Facts sit in columns of label over value; nested cards dissolve into hairline-separated rows. Until the details of a new game have arrived, a hairline sweeps along the lower edge of the art and "Loading details" stands where they will.
- Overlays use one dimmed backdrop and one clear surface. Prefer hairline-separated rows over cards; avoid nested cards anywhere.
- An overlay's title, its filter chips and its close button share one top row on one centre line, with no caption under the title. An overlay hugs its content's height and keeps a 32 px margin from the window and 20 px of padding.
- A set of exclusive choices (the franchise filter) is a row of chips; exactly one is always selected.
- The first start is one column: the crate with the total on it, the title, where the games came from, the next step. The numbers stand in columns with a hairline between them, never in a table: sign and name (13, 600), the number (22, 700), then installed and not installed (12.5, muted). It stays small and lets space do the work: 48 px between its parts, covers 76 wide that hardly tilt. Covers are thrown in from both sides in one steady stream, above all text, so that nothing is ever covered. With Windows' animations off none is thrown: the first five found stand in the crate.
- Use 8 px as the small spacing rhythm, 14-22 px between related groups, and 32-48 px for major insets.

## Pop-ups

Whatever opens over the app is one of these, built from `ui/src/popup.tsx` and the `popup` class (the `raised` colour, one hairline, one shadow).

| Kind     | What it is for                         | Shape                                                                             |
| -------- | -------------------------------------- | --------------------------------------------------------------------------------- |
| Dialog   | Options, Media, Franchise              | radius 14 over the scrim, a heading line of 56 with the title and the way out      |
| Question | anything that needs a yes              | 368 wide, centred, over whatever is open: title, one or two sentences, two answers |
| Menu     | search choices, right click, a choice of a row | radius 10 at the control that opened it, rows of 32                                |
| Notice   | what Sundown is doing                    | radius 10, 320 wide, bottom right                                                  |

- One text edge. Title, rows and the right end of the controls stand 24 px from the edge of a dialog (12 outside, 12 inside the row), 16 px in a menu (6 and 10). The wash of a hovered row reaches 12 px past its text on both sides.
- A row says what it is on the left and how to change it on the right. The left is a name (14, 600) and at most one line that says what it does (12.5, muted); the right is a switch, a button, or the verb of a row that does one thing. Name and verb never repeat each other: "Find games", "Scan". A row that has one thing to do answers anywhere along it, and its verb lights up with it.
- Rows are 56 high. Rows that belong together touch; groups are kept apart by one hairline on the text edge with 8 px on both sides. No headings over groups, no cards, no icons in rows.
- Buttons are 32 high and at least 76 wide, so the right edge of a page reads as one column. Quiet is the rule; the filled primary button is for the one step that gets the player further (Begin, the yes of a question), and red for what cannot be undone.
- A question names its answers by what they do ("Reset", "Keep open"), never Yes, No or OK, and puts the one that does it first. The keyboard starts on Cancel. A click elsewhere and Escape take the question back; they answer nothing.
- Muted text on a pop-up is one step lighter than on the canvas (`--note`), so it keeps its contrast on the lighter ground.

## Interaction rules

- The accent is reserved for the next step, what is active, and the headings of the history. Play carries it in its triangle and fills with it under the pointer, on a cover and on the page of a game, so that the art stays the loudest thing on screen.
- Every interactive control defines rest, hover, press, focus and disabled deliberately.
- Hover and press feedback changes tone or opacity without large motion. Covers grow about 5 percent (tiles 4) and deepen their shadow, which reads as coming forward rather than hopping, and they take on a ring in their own artwork color. Any surface that scales on hover needs matching padding on its scroller, or the growth is clipped at the edges.
- Sundown draws its own focus ring on `:focus-visible`, so a click never leaves a box behind.
- Labels are centred optically, not arithmetically. A word of capitals and x-height sits low in its line box, so a compact button carries one more pixel of bottom padding than top (ghost: `10,5,10,6`).
- Primary actions answer a click as well as a hover. Play and Back overshoot to 1.04 and settle, which is what separates responsive from merely styled.
- Scrolling has weight. A notch of the wheel starts softly, goes half a row and rolls out; further notches add to it, so a flick reaches far. It lands softly at either end and never overshoots. A press stops it, and the click goes to what is under the pointer; the scroll bar and the keyboard take over at once. Touchpads follow the finger. While covers rush past, none of them answers to the pointer, and the one under it comes forward as the shelf comes to rest. What only scrolls sideways, like the franchise timeline, moves the same way: wheel down goes right.
- Scroll bars hide at rest and show while scrolling, hovered or dragged. Each sits in a fixed 6 px gutter that is kept whether the bar shows or not, so nothing moves when it appears; the bar never grows, only the thumb brightens.
- A window size change carries its content across rather than snapping it. The frame is the compositor's to animate; the shelf re-columning underneath in a single frame is Sundown's, and it dissolves through the change instead.
- Sundown opens on its own collection. The launch sequence covers the library load rather than following it, and background work starts only once the shelf is on screen.
- Background work reports one activity and one progress value, never a raw count or an internal stage, and never blocks the library. Notices are cards stacked up from the bottom right, newest on top, so an arrival moves none of the others; they sit above Options so work started there is seen, and behind a question, which covers everything. A live tally rides on the card's second line as icon-and-number pairs (12 px Lucide icon in the muted colour, caption-style number, 4 px between icon and number, 14 px between pairs), each named by a tooltip and an accessible name: the import notice shows Check (Added) and Hourglass (Processing, hidden at 0). A finished scan with nothing found still says so: "No new games added".
- While whole-library work runs (refresh covers, add by executable), search, the list, Add and Scan (in Options) and Options' maintenance actions are disabled rather than queued.
- Progress is a hairline, not a bar.
- Endless animations pause when unseen; lists never animate per row. Animated crowds use a fixed pool of reused elements moved by render transforms only, with a capped queue: past it a game is counted, not shown.
- A skeleton stands only for something that will arrive or be known not to, holds the same box and corners as its content, and only single long waits breathe; lists never do.
- Copy is short, warm, and in English.
- Destructive actions always require an in-app confirmation; light-dismissible surfaces never dismiss a destructive choice.
- Keyboard and mouse: Ctrl+F goes to the search and does nothing under an overlay; Escape, and right-click on Game Details, step back one layer at a time; right-click on a cover or rail row opens the context menu; Left and Right step through media. Tab walks through everything that is shown, Enter and Space press what has the ring, and a dialog keeps Tab inside itself (`inert` on what it covers).

## Motion contract

Easing is `CodecEase`, spline `0.2, 0.7, 0.2, 1`. Nothing bounces.

| What                          | How                                                                                                                                                                                   |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Anything that comes and goes  | `Reveal`: opacity and a 10 px rise, 220 ms in and out. `reveal-soft` without the rise for page swaps, `reveal-drawer` slides 26 px from its edge, `hold` keeps its box and only fades |
| Library and details           | crossfade through `reveal-soft`                                                                                                                                                       |
| Window resize                 | content dips to 0.4 opacity and back over 280 ms                                                                                                                                      |
| List rows, rail marker        | 140 ms; the marker grows from its centre                                                                                                                                              |
| Buttons, chips, tab underline | 150 ms brushes; the underline grows from the centre and fades                                                                                                                         |
| Play                          | 180 ms; hover fills with the accent, press settles; click pulse to 1.04 rising in 90 ms                                                                                                          |
| Covers                        | 300 ms; hover scale 1.055 with shadow `0 16 38 -6 #8C000000` (rest `0 8 22 0 #5C000000`), press settles to 1.015; ring fades in                                                       |
| Mouse wheel                   | 180 px a notch, up to 1.8 times that in a flick; speed builds over 50 ms and falls to a third every 200 ms, about 0.7 s for a single notch                                               |
| Reset                         | names and covers leave one by one, the sidebar slides out last, the greeting comes in                                                                                                  |
| Scroll bar                    | opacity 200 ms, hides 1 s after the last movement                                                                                                                                     |
| Hairline sweep                | a 40 percent segment, 1.7 s, spline `0.5, 0, 0.5, 1`, endless                                                                                                                         |
| Skeleton breathe              | 1 → 0.55 → 1 over 2.4 s, after 0.4 s so a quick load never moves                                                                                                                      |
| Notice spin                   | 1.1 s per turn, only while the class is set                                                                                                                                           |

Launch: eight cover tiles, four across and two down so that the picture lies as wide as the window, 120x180 each, rise in from 120 ms (with fewer than eight games one row of up to four), 70 ms apart, 360 ms each; an orange line sweeps the mosaic from 450 ms (870 ms crossing, gone by 1320); the mosaic contracts to 0.84 at 1350 and settles to 0.28 opacity at 1450; the app icon, 96 px and without a word beside it, fades up at 1480. The overlay holds until both a 2.2 s floor and the library load are done, then leaves over 300 ms scaling to 1.035. A failed load still dismisses it. With Windows animations off it shows the resting composition for 450 ms and leaves without motion, and nothing else in the app moves either.

Reset: the library that is on screen leaves piece by piece from 200 ms, names sliding left and covers dropping and shrinking, however many there are. From 1.65 s the emptied sidebar slides out to the left as a whole, without fading. At 2.2 s, and only when everything is deleted, the greeting of a first start comes in: heading, text and button rise one after another and the red panda slides in from the right, all within 1.1 s. With Windows animations off the window is empty until the greeting is there.

## Website

The website carries the identity furthest:

- **The sun is the o.** The wordmark is "Sundown" in Gabarito, and its o is a flat orange disc that sets behind the mountains of a painted valley, watched by a red panda beside a glowing handheld. The mark is a sun behind five game cases. Every icon on the page has that sun in it. On a dusk tile the mark is also the icon of the app (`app/icon.ico`, `ui/public/icon.png`), made from `website/public/favicon.svg`.
- **Colours** are tokens in `website/src/index.css`: dusk `#26384A`, night `#121A25`, paper `#FFF0DC`, haze `#B3BCC6` for quiet text and the sun `#FF6A3D`, which belongs to the sun itself, the icons and the search. The light of the handheld is `#FFC673`.
- **Motion** happens once: the sun falls into the word, an icon plays when it comes into view. After that only scrolling, the pointer and clicks move anything.
- **The download button** belongs to the valley: under the pointer it turns to night, its icon glows like the handheld and fireflies rise from it; a click answers with "On its way". It is dark in both places, because the orange belongs to the sun: small at the lower right of the opening (on a phone under the text), large with a glowing icon at the end. Only one download button is in view at a time.
- **The opening's text** is centred in the free sky between the top edge and the name, a little above the middle (45 % of the free room above, 55 % below).
- **The header** stays away while the large name stands: it slides in once the name has set, so "Sundown" is on the screen once.
- **The end of the page** is the valley by night, free of text. It moves up with the footer and its meadow fades into the footer's night blue, so there is no edge.

## Brand

Sundown promises two things: it is the fastest game library there is, and the calmest. The line for both is "Fast when you ask. Asleep when you don't."

- **Shrimp** is the red panda who shows it, and the only illustration Sundown has. He runs while something is being done, sleeps when there is nothing to do, and stands when he has something to tell. He appears once at a time, never as a badge, a pattern or a background. In the app he sleeps: in onboarding, in the empty state and at the foot of the sidebar, which hides him whenever the library is empty, so he never competes with himself.
- **The hairline** is the ground he runs on. It is grey and still at rest, and a light runs along it while Sundown works: in the app in the design's primary colour, outside it in Shrimp's orange.
- **Colour** belongs to the covers. Sundown is grey, and Shrimp's orange `#E86B29` and red `#A3211E` are the only colours of the brand. Text on orange is dark, `#1C1C1C`; white is too faint on it.
- **The wordmark** is the one of the website, described there. It is made for the outside: README, website, releases. In the app and in a sentence the name is Sundown, in the typeface around it.
- **The voice** is short and warm, with a dry joke where there is room for one. It says a number rather than an adjective, and only numbers that were measured.

The head of the README is the picture of the website (`website/public/og.png`). The other files are in `docs/brand/`: Shrimp in his three poses, the download button and the bars that show how long a first search took over the versions.

The screenshots in the README show game covers, so they are not in the repository but attached to pull request #226. Its text has to keep them, or GitHub no longer shows them to visitors.
