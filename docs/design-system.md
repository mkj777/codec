# Codec Design System

Codec is a minimalistic, focused and design-driven Windows desktop application.

## Philosophy

- Less is more, in every notice, every part of the UI and every piece of feedback. The point is not to give the user all the information there is, but as little as they need: what the app is doing and how far along it is. That is the sweet spot where the user knows without being overwhelmed.
- Be deliberate about what is shown and what is not, so the app stays as clean and minimal as possible.
- The look is modern and custom, not stock Windows UI. Codec should feel like a clean modern application, not a classic Microsoft one.
- Icons are quicker to understand than text, so use them to cut text, but keep the balance: not everything an icon, not everything text. A button that connects Steam carries the Steam icon so nobody has to read it; an explanation of what it does can say "Steam" in words.
- UI text is English: English wording and "." as the decimal separator.

The Codec v2 reference (an 1800 px frame) set the direction; Codec ships a 1280x760 window, so the reference is read as proportions, not pixels. Space scales by about 0.72, display type near 0.72, and body type barely moves, because 13 px is 13 px at any width. The values below are the ones the code depends on. `Codec.Avalonia/Styles/*.axaml` is the source of truth when they drift.

## Visual language

## Designs

Codec ships two designs and a design changes colours only: no layout, type, radius or motion differs. Each is a file of colour tokens in `Styles/Themes/` (`Codec.axaml`, the default, and `Classic.axaml`), selected through `Application.RequestedThemeVariant` and chosen in Options, which saves the name in `settings.json` (`Theme`). Brushes live once in `Colors.axaml` and follow the tokens, so a new colour is a token in both files and a consumer that uses `DynamicResource`; never a hex in a view or style. The only hex left outside `Themes/` are constants that are not a design colour: the gold own-copy badge, the Windows close red, black shadows and the mask alpha ramps.

- **Codec**: the warm palette below.
- **Classic**: the neutral grey of the first mockup. Canvas `#202020`, surface `#272727`, rail `#191919`, white text, muted `#8A8A8A`. Primary is light grey `#F0F0F0` with dark `#1C1C1C` label text, and washes and lines are white alpha. The favourite gold stays.

The palette values in the next section are Codec's.

- Background: `#1C1A17`
- Primary action: `#E76C2B`
- Favorite and warning accent: `#D4A832`
- Secondary accent: `#C4956A`
- Primary text: `#F3EDC9`
- Muted text: `#9E8E78`
- Typeface: Nunito, one face for everything from the wordmark to a caption. Weight carries hierarchy before size; Codec uses 500, 600 and 700 only.
- Corners come from one scale by role, never ad hoc (see Tokens). Fully round only for genuinely circular actions, the Play pills, toggles and the scroll thumb.
- Separation: warm alpha lines over whatever sits beneath them, `#17F3EDC9` for structure and `#0EF3EDC9` for rows, used only where tone and space do not already separate.
- Interaction washes: `#14F3EDC9` on hover and `#1FF3EDC9` on press. Quiet is the goal, invisible is not: below roughly 5 percent alpha a hover measures the same as rest on a near-black surface and the app reads as broken rather than as restrained.
- The base theme's own palette is retuned to these colors rather than left at its defaults. Anything not templated explicitly still draws from it, so a stray grey hover or blue accent means a theme key was missed, not that a control needs its own style.
- Codec supplies its own `Button` template. The base theme paints hover, press and focus inside its template, where no setter on the control can reach, and patching that one control at a time had already been done four times. Codec's template draws exactly the contract its styles use, background, border, corner radius and padding, and nothing else, so a button looks like whatever its style says and never more.
- The same trap applies to any control Codec has not templated: the scroll thumb, the toggle switch and the rail list each needed a `ControlTheme` for the same reason. When a control shows a colour Codec never chose, that is the fix, not another setter.

## Tokens

### Type

| Role                       | Size | Weight    | Notes                       |
| -------------------------- | ---- | --------- | --------------------------- |
| Hero title (no logo)       | 56   | 700       | line height 67 (descenders need room; the game-name stand-in is 42 on 50) |
| Onboarding title           | 48   | 700       | line height 58              |
| Onboarding subtitle        | 28   | 700       |                             |
| Screen title               | 26   | 700       |                             |
| Empty title                | 24   | 700       |                             |
| Title (Options)            | 21   | 700       |                             |
| Wordmark                   | 18   | 700       |                             |
| Heading                    | 16   | 700       |                             |
| Blurb                      | 15   | 500       | line height 25, `#E6F3EDC9` |
| Body, rail row             | 13.5 | 500 / 600 | body line height 21         |
| Meta value                 | 13   | 500       |                             |
| Factline                   | 12.5 | 500       | muted, tracking +0.25       |
| Button, chip               | 12.5 | 600       |                             |
| Caption, meta label, count | 12   | 500       | muted; count at 0.8 opacity |

`LetterSpacing` is absolute in Avalonia, so display tracking is resolved per size at -0.015 em (18 → -0.27, 56 → -0.84). A new display size needs its own value.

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
| Close hover / press      | `#C42B1C` / `#B4261A`, white glyph                         | a Windows convention, not a Codec colour                                           |

### Shape and size

- Radii: small 6 (chips, tags, menu items, small buttons), medium 10 (fields, cards, covers, popups), large 14 (panels, dialogs, overlays), pill 999. A shape inside a 1 px border takes one less (medium inset 9). A side flush against an edge stays 0.
- Window 1280x760 by default, minimum 980x620. Caption strip 36 high; caption buttons 46x36, square, with 14 px glyphs (12 for maximize).
- Rail 240 open, 0 closed, no residual icon rail. Mascot slot 140 high. Icons are Lucide, outline only, stroke 1.75.
- Buttons: minimum height 30, padding 12,6; ghost 30 high, padding 10,5,10,6. Play pill padding 20,8 at 13.5 px, large 26,12 at 14.5 px; text `#221E19`. Details Play 170x58 minimum, icon ghost 36. Back is a quiet icon button, 28x26 like the rail toggle; the details gear is its larger sibling: 36x36 with an 18 px icon in the text colour at 80% opacity.
- Library inset 32 at the sides and 46 at the foot; the shelf has no header row and nothing masks its top. The shelf scroller spans the whole window, caption strip included, so covers scroll all the way up under the strip; the repeater's 44 px top margin (the strip's 36 plus an 8 gap) puts the first row 8 px below the strip at rest, with room for its hover growth. Covers are 2:3 around a 204 px target (was 189, 210 before that) with a fixed 26 px gap (was 20, 16 before that): the column count comes from the target, the width fills the row, and the height is derived from it. The shelf's scroller spans the host so a hovered card's growth and shadow are never clipped.
- Notice cards 320 wide, padding 16,12, 8 apart.
- Details: art on the upper three fifths, facts on the lower two. Layout classes by the width of the facts pane: comfortable from 900, compact from 680, tight below that or at a page height of 700 or less, where the side column drops below the copy. Fact type and platform icons scale continuously across 520 to 1180 px. The logo box is `clamp(width × 0.14, 140, 240)` high with an inset of `clamp(width × 0.03, 20, 64)`. Game Settings is 300 to 420 wide (a quarter of the page).

### Icons

- Icons come only from Lucide, outline only. Brand marks (Steam and the like) come from Simple Icons, drawn as Paths. No Unicode symbols or emoji as icons, in markup or in strings built in code; arrows, check marks and bullets are Lucide icons.
- Icons identify sections and actions where they save reading: a section selector, a button that starts something, a menu item. The rows of a list do not each carry an icon; text leads there.
- One stroke throughout: 1.75. An icon next to text takes the text's colour and sits after or before the label with a 6 to 8 px gap.

## Window rules

- The window is a Windows window first. Caption buttons use platform metrics, 46 wide and the
  full height of the strip, square, flush into the corner, with the standard red close. Codec's
  own button language does not apply here. Maximized, the single corner pixel must still be Close.
- Caption elements carry a `WindowDecorationProperties.ElementRole` so the OS knows what they
  are. The maximize role is what produces the Snap Layouts flyout; without it the buttons are
  ordinary client-area controls and Windows offers nothing. With a `TitleBar` role the OS owns
  drag, double-click to maximize and the system menu, so Codec adds no handlers for them.
- Anything in the top strip that is not a control drags the window, including the rail header.
  An element needs a background to be hit-testable at all; a transparent one is enough.
- The window remembers where it was left: position, size and maximized state, validated against
  the screens that still exist. Save `ClientSize`, not `FrameSize`: `Width` and `Height` restore
  the client area, and mixing them grew the window by the frame on every launch. Capture the
  normal size one dispatcher pass after a state change, because `ClientSize` changes before
  `WindowState` does and maximizing would otherwise overwrite the size the player chose.
- DWM rounds the corners and draws a frame colour that disappears against a dark desktop.
- Codec stays opaque. Mica was measured and rejected: at a tint that preserves the palette it is
  invisible, and at one where it reads it turns the rail and caption neutral grey.

## Layout rules

- Options is one surface, 440 wide, and never wider: the 252 px question card opens to its right and the 200 px debug card to its left, which together fill a 980 px window. Its height follows the window (the window height less a 32 px margin at the top and bottom, at most 480) and the content of the open section scrolls inside it, so the surface is always fully inside the window and text never shrinks to fit. A header (title left, close button right, on one centre line) is followed by a section selector, then the scrolling section, then the foot: the version on the left and the GitHub mark (Simple Icons, since Lucide carries no brand marks) on the right as a quiet icon button. The foot stays visible in every section.
- The section selector is a row of three equal tabs under the header, each an icon and a short label side by side, with a hairline under the row across the whole surface. Library (Lucide library glyph): Add games, Scan for games, Hidden and ignored. Steam (Steam's mark from Simple Icons): the account with Connect, Sync now and Disconnect, then Launch Steam quietly. App (Lucide sliders glyph): Scan on startup, Close to tray, Design, then Check for updates and Reset Codec. A section that does not apply is absent, not disabled (Hidden and ignored exists only while something is hidden). Options opens on Library. A tab is a plain `Button` that runs one command with its section as parameter and takes the `on` class one-way from the view model; the chosen tab shows its icon and label in the text colour and a 2 px primary-colour underline that grows from its centre and fades in over 150 ms, while the others stay muted and answer a hover with the wash. The fill stays out of the tabs: orange fill is Play's. Tab reaches the tabs, Left and Right move between them and keep the keyboard on the chosen one, and a section change closes an open question and scrolls the content to its top.
- Options rows are text-led: a 13.5 px 600 label, a caption beneath only where the choice is not obvious, and the control on the right. A row that is one action is a whole-row button (`setting-action`) that answers anywhere along it; a row and an action share one padding and minimum height (44), so rows without a caption are equally tall. Rows carry no icons; groups are separated by space or one hairline, with no headings. Toggles carry no On/Off text. A question (Reset, Disconnect) is a 252 px card beside the surface, never a row that opens inside it. Opening Options puts the keyboard on the chosen tab, Tab cycles inside it, and closing returns the keyboard to where it was. Steam's mark leads Connect. Onboarding keeps the window buttons reachable above it. In a debug build the debug tools sit in a 200 px card beside the surface on its left, so they never move a row.
- The sidebar holds the brand row, search, the game list, the mascot and Options, in that order; Add and Scan live in Options, not in the sidebar. Its rows answer in primary-colour washes (orange in Codec, white in Classic), never in a neutral grey that is not the design's primary, and long names truncate rather than widening or scrolling the list sideways. A favorited game carries a star in its row, and the rail marks the current game however it was opened.
- Game Details artwork reaches the top edge of the window and the caption strip sits on the picture. Where a game has a logo, the logo is the title; the name is not repeated as text beneath it. While the logo loads the name holds its place on the logo's skeleton. With no logo, or one that failed, the name stands in a shade rather than on a label: a canvas-colour gradient that starts at the art's left edge, runs out to the right and is gone a little past the end of the name, with a soft vertical falloff so it has no edge or corner. The name is set at 42px (`hero-name`, page-title at 75%) and the shade bleeds out through negative margins, so nothing shifts when it goes.
- The two halves of Game Details come from the page's own height, so nothing below the art moves when it arrives. The art is anchored to its foot and fills the band; a hero that cannot load gives way to the cover.
- The top strip is one line of chrome across the whole window: the wordmark and rail toggle over the sidebar, then minimize, maximize and close on the far right. Everything on it shares a centre line, and nothing else competes for that height. Back belongs to the window, not to the artwork it used to sit on. Caption buttons rest at 0.8 opacity and go to full on hover. Back and the rail toggle are quiet 28x26 icons at 0.7 opacity with no plate, answering with a wash. The details gear sits on the art rather than in the chrome, so it is the same family at a larger size: 36x36, 20 px icon, cream, full opacity, same wash and click pulse.
- A scrim in the canvas colour runs along the top of the details art, under the caption strip, 64 px tall fading to nothing. Its strength follows the art: the average luminance of the top 14 percent of the picture is measured once per image (off the UI thread, cached by source) and mapped from 0.22 to 0.62 onto 0 to 0.85 opacity, so dark art gets none and bright art enough for the icons to read. It animates over 220 ms.
- A round glow in the canvas colour sits in the bottom-right corner of the details art, under the gear: 160 px across, opaque at the corner and fading to nothing. It uses the same curve (0.22 to 0.62 onto 0 to 0.9 opacity) on the average luminance of the picture's bottom-right corner (right 12 percent, bottom 30 percent of the image, an approximation since the art is cropped to the band). Both regions come from one decode in `ArtLuminance`, with the same cache, stale-result guard and 220 ms animation.
- Controls that persist across a state change keep their height. The sidebar toggle sits at the rail's right edge while the rail is open and at the caption strip's left edge once it is closed, but both share the caption strip's centre line so it never appears to jump vertically.
- The wordmark is the way back to the shelf.
- Library covers are the content. Never render titles beneath them and never add a Continue hero. An uninstalled game's cover rests in greyscale and takes its colour back under the pointer. Wide artwork is letterboxed whole on the flat card surface, never cropped and never given a blurred backdrop.
- Recent is the twelve most recently played games and nothing else: a game that was never launched (from Codec, or in Steam) is not recent, however new it is. An empty Installed or Recent view shows the empty library's look without its actions, the sleeping mascot over "None installed! Wow, do you even need me?" or "No recents."; a search or source filter that finds nothing does not.
- Favouriting is right-click only. A cover or a rail row opens Codec's context menu at the pointer: a `dropdown-popup` surface in the overlay layer with `menu-item` rows (icon and label, the dropdown row's padding, wash and text colours). There is one menu, owned by the window; it never opens under a modal surface, and a right-click on a rail row opens it rather than collapsing the rail.
- Nothing that filters or orders the shelf sits in the library. View (All, Installed, Recent), sort and source live in one popup behind the filter icon beside the rail search; the source section is absent with a single source. The search field draws no border, hover and focus lift its fill. The game count (`142 games, 1.3 TB`) is one muted line at the foot of the shelf and takes a scroll to reach.
- Game Details keeps the information order of the WinUI page: hero actions, summary facts, metadata and description, taxonomy, then platforms, media and links. Facts sit in columns of label over value; nested cards dissolve into hairline-separated rows.
- Overlays use one dimmed backdrop and one clear surface. Prefer hairline-separated rows over cards; avoid nested cards anywhere.
- An overlay's title, its filter chips and its close button share one top row on one centre line, with no caption under the title. An overlay hugs its content's height and keeps a 32 px margin from the window and 20 px of padding.
- A set of exclusive choices (the franchise filter) is plain `Button.chip`s that run one command with the choice as parameter; the selected one takes the `on` class one-way from the view model, so exactly one is always selected. Never bind a toggle's checked state two-way for this.
- Use 8 px as the small spacing rhythm, 14-22 px between related groups, and 32-48 px for major insets.

## Interaction rules

- Orange is reserved for the primary next action. In the sidebar it speaks through colour rather than fill, and Play is the one filled action.
- Every interactive control defines rest, hover, press, focus and disabled deliberately.
- Hover and press feedback changes tone or opacity without large motion. Covers grow about 5 percent (tiles 4) and deepen their shadow, which reads as coming forward rather than hopping, and they take on a ring in their own artwork color. Any surface that scales on hover needs matching padding on its scroller, or the growth is clipped at the edges.
- No control shows the base theme's focus rectangle. Codec draws its own ring on `:focus-visible`; the adorner is switched off so a click never leaves a white box behind.
- Labels are centred optically, not arithmetically. A word of capitals and x-height sits low in its line box, so a compact button carries one more pixel of bottom padding than top (ghost: `10,5,10,6`).
- Primary actions answer a click as well as a hover. Play and Back overshoot to 1.04 and settle, which is what separates responsive from merely styled.
- Scroll bars hide at rest and show while scrolling, hovered or dragged. Each sits in a fixed 6 px gutter that is kept whether the bar shows or not, so nothing moves when it appears; the bar never grows, only the thumb brightens.
- A window size change carries its content across rather than snapping it. The frame is the compositor's to animate; the shelf re-columning underneath in a single frame is Codec's, and it dissolves through the change instead.
- Codec opens on its own collection. The launch sequence covers the library load rather than following it, and background work starts only once the shelf is on screen.
- Background work reports one activity and one progress value, never a raw count or an internal stage, and never blocks the library. Notices are cards stacked up from the bottom right, newest on top, so an arrival moves none of the others; they sit above Options so work started there is seen. A live tally rides on the card's second line as icon-and-number pairs (12 px Lucide icon in the muted colour, caption-style number, 4 px between icon and number, 14 px between pairs), each named by a tooltip and an accessible name: the import notice shows Check (Added) and Hourglass (Processing, hidden at 0). A finished scan with nothing found still says so: "No new games added".
- While whole-library work runs (refresh covers, add by executable), search, the list, Add and Scan (in Options) and Options' maintenance actions are disabled rather than queued.
- Progress is a hairline, not a bar.
- Endless animations pause when unseen; lists never animate per row. Animated crowds use a fixed pool of reused elements moved by render transforms only, with a capped queue: past it a game is counted, not shown.
- A skeleton stands only for something that will arrive or be known not to, holds the same box and corners as its content, and only single long waits breathe; lists never do.
- Copy is short, warm, and in English.
- Destructive actions always require an in-app confirmation; light-dismissible surfaces never dismiss a destructive choice.
- Keyboard and mouse: Ctrl+F opens the rail first if it is closed and does nothing under an overlay; Escape, and right-click on Game Details, step back one layer at a time; right-click on a cover or rail row opens the context menu; Left and Right step through media.

## Motion contract

Easing is `CodecEase`, spline `0.2, 0.7, 0.2, 1`. Nothing bounces.

| What                          | How                                                                                                                                                                                   |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Anything that comes and goes  | `Reveal`: opacity and a 10 px rise, 220 ms in and out. `reveal-soft` without the rise for page swaps, `reveal-drawer` slides 26 px from its edge, `hold` keeps its box and only fades |
| Library and details           | crossfade through `reveal-soft`                                                                                                                                                       |
| Rail collapse                 | width over 180 ms, content fades over 160 ms, CubicEaseOut                                                                                                                            |
| Window resize                 | content dips to 0.4 opacity and back over 280 ms                                                                                                                                      |
| List rows, rail marker        | 140 ms; the marker grows from its centre                                                                                                                                              |
| Buttons, chips, tab underline | 150 ms brushes; the underline grows from the centre and fades                                                                                                                         |
| Play                          | 180 ms; hover lifts 1 px, press settles; click pulse to 1.04 rising in 90 ms                                                                                                          |
| Covers                        | 300 ms; hover scale 1.055 with shadow `0 16 38 -6 #8C000000` (rest `0 8 22 0 #5C000000`), press settles to 1.015; ring fades in                                                       |
| Scroll bar                    | opacity 200 ms, hides 1 s after the last movement                                                                                                                                     |
| Hairline sweep                | a 40 percent segment, 1.7 s, spline `0.5, 0, 0.5, 1`, endless                                                                                                                         |
| Skeleton breathe              | 1 → 0.55 → 1 over 2.4 s, after 0.4 s so a quick load never moves                                                                                                                      |
| Notice spin                   | 1.1 s per turn, only while the class is set                                                                                                                                           |

Launch: nine cover tiles rise in from 120 ms, 70 ms apart, 360 ms each; an orange line sweeps the mosaic from 450 ms (870 ms crossing, gone by 1320); the mosaic contracts to 0.84 at 1350 and settles to 0.28 opacity at 1450; the wordmark fades up at 1480. The overlay holds until both a 2.2 s floor and the library load are done, then leaves over 300 ms scaling to 1.035. A failed load still dismisses it. With Windows animations off (`SPI_GETCLIENTAREAANIMATION`) it shows the resting composition for 450 ms and leaves without motion.

## Avalonia pitfalls

These broke silently before. Each one looks fine in a static capture.

- An animation on a fixed class of a permanently mounted control runs once, at attach, and never again; `IsVisible` does not re-trigger it. State that comes and goes drives a class, which is what `Reveal` does.
- A control's `Transitions` replace the base set rather than extending it. Re-declaring them in a class style such as `Button.play` silently snaps every property left out.
- No interaction rule may change a property its control does not transition.
- Keyframes cannot target `RenderTransform`, only individual transform properties; a scale pulse is a transition on a class.
- Equal-weight setters resolve by application order, not specificity: the click pulse has to sit last in `Controls.axaml` to beat a hover rule.
- There is no ancestor selector. A press that belongs to a parent comes through `Interaction.PressClass`; styling the transparent hitbox itself moves no pixels.
- An endless animation cannot run through `RunAsync`; it must be a style on a class with `PlaybackBehavior="OnlyIfVisible"`. Opacity does not count as invisible, so a breathing element lives inside a `Reveal`, never inside a `.hold`.
- A `Border` that clips also clips its own shadow: the outer border casts, an inner one clips. `Button` has no `BoxShadow`, and an `Effect` is clipped to the element's bounds, which is why the Play glow was removed rather than squared off.
- The base `TextBlock` style sets no `Foreground`, so a button can colour its own label. It does set weight, so rail labels take theirs directly.
- `ThemeAccentBrush` is not redeclared globally; the video view sets it for its own subtree, or its slider is blue.
- An attached behaviour whose default equals the value set in markup never fires its change handler; `CoverGrid.TargetWidth` defaults to 0 for that reason.
- `Grid.Row` and `Grid.Column` set by layout-class styles lose to local values; the markup must not set them.
- A hand-written `InitializeComponent` shadows the generated one and leaves named fields null.
- LibVLC: the video surface is a native child window and paints over anything Avalonia composites on it, so controls stand beside or below a trailer. Bind the player on the surface's own attach, hand it a null player before disposing, and run with `--adaptive-logic=highest`, or adaptive streams open a second VLC window.
- `ItemsRepeater` with `UniformGridLayout` mishandles bursts of single Remove/Insert notifications (covers vanish until a scroll, one card stranded) and throws on Move. A wholesale change to the bound collection is one Reset (`ReplaceAll`); only a couple of edits go incrementally.
- A negative margin that must reach a distant edge has to add up every offset on the way, including ones set in code-behind (the hero logo box's inset scales with the band); a hard-coded value silently stops short.
- Slider thumbs mark their own press as handled; seek handlers must listen to handled events too.
- In a ScrollViewer, star rows collapse to content size (infinite measure), so never rely on `*` rows to centre or equalise content. Use `Grid.IsSharedSizeScope` with `SharedSizeGroup` on `Auto` rows, or a fixed size.
- Missing in Avalonia, with no clean workaround: `backdrop-filter`, colour-matrix filters, text shadow, blend modes, and an `aspect-ratio` layout primitive.

## Brand signature

The sleeping red panda is the single memorable illustration. It belongs in onboarding, the empty state, and the sidebar rest area; do not multiply it into decorative badges or backgrounds. It appears once at a time: the sidebar hides it whenever the library is empty, so it never competes with the empty-state illustration.
