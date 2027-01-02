import { Download, LoaderCircle, Play, UsersRound, Wrench } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useEffect, useMemo, useState } from "react";
import { Franchise, timeline } from "./Franchise";
import { GameSettings } from "./GameSettings";
import { Media } from "./Media";
import { ask, type PictureTones, toGame } from "./native";
import { Hairline, IconButton, openLink, Reveal, usePulse } from "./parts";
import { entry, launcherOf } from "./shelf";
import { type Detail, play, set, share, useApp, useLaunch, useProgress } from "./store";
import { controller, count, date, platforms, playtime, sizeOf, speed } from "./text";

export function Details() {
  const id = useApp((s) => s.game);
  const revision = useApp((s) => s.revision);
  const game = useMemo(() => (id ? (ask("game", id) as Detail | undefined) : undefined), [id, revision]);
  const [last, setLast] = useState<Detail>();
  if (game && game !== last) setLast(game);
  const shown = game ?? last;
  const overlay = useApp((s) => s.overlay);
  return (
    <>
      <Reveal open={!!game} inert={overlay === "media" || overlay === "franchise"} class="absolute inset-0">
        {shown && <Page key={shown.Id} game={shown} />}
      </Reveal>
      {shown && (
        <>
          {overlay === "settings" && <div class="absolute inset-0" onClick={() => set({ overlay: null })} />}
          <Reveal open={!!game && overlay === "settings"} layer from="right" class="game-settings absolute right-0">
            <GameSettings game={shown} />
          </Reveal>
          <Reveal open={!!game && overlay === "media"} layer class="absolute inset-0">
            <Media game={shown} />
          </Reveal>
          <Reveal open={!!game && overlay === "franchise"} layer class="absolute inset-0">
            <Franchise game={shown} />
          </Reveal>
        </>
      )}
    </>
  );
}

/** Bright art gets a shade so the icons on it stay readable, dark art gets none. */
const shade = (light = 0, strongest: number) =>
  Math.min(1, Math.max(0, (light - 0.22) / 0.4)) * strongest;

const answers = { play: ["Launching", 12_000], install: ["Requesting", 4000], failed: ["Failed", 1400] } as const;
const tips = (launcher = "") =>
  ({ play: "Launch game", install: `Install through ${launcher}`, installing: `${launcher} is installing it`, broken: "Missing launch target", none: "" });

function PlayButton({ game }: { game: Detail }) {
  const [pulse, answer] = usePulse();
  const [feedback, setFeedback] = useState<keyof typeof answers | null>(null);
  const failed = useApp((s) => s.failed === game.Id);
  const launch = useLaunch(game);
  useEffect(() => {
    if (failed && feedback) setFeedback("failed");
  }, [failed]);
  useEffect(() => {
    if (!feedback) return;
    const timer = setTimeout(() => setFeedback(null), answers[feedback][1]);
    return () => clearTimeout(timer);
  }, [feedback]);
  const progress = useProgress(entry(toGame(game)));
  if (!launch || launch === "none") return null;
  const installing = launch === "installing";
  const busy = installing || feedback === "play" || feedback === "install";
  const Icon = launch === "install" ? Download : Play;
  return (
    <button
      disabled={busy}
      data-tip={feedback && !installing ? "" : tips(launcherOf(String(game.ImportedFrom ?? ""))?.name)[launch]}
      onClick={() => {
        // Blitz also reports clicks on a disabled button.
        if (busy) return;
        answer();
        setFeedback(launch === "install" ? "install" : "play");
        play(game.Id);
      }}
      class={`${pulse} play ${installing ? "waiting" : ""} flex h-11 min-w-[116px] items-center justify-center gap-[9px] rounded-full px-5 text-[15px] font-semibold`}
    >
      {busy ? <LoaderCircle size={16} strokeWidth={1.75} class="spin" /> : <Icon size={16} strokeWidth={1.75} />}
      {installing ? "Installing" : feedback ? answers[feedback][0] : launch === "install" ? "Install" : "Play"}
      {installing && progress && (
        <span class="ml-[3px] flex gap-3 text-[13px] text-muted">
          <span>{share(progress)}</span>
          {progress.total > 0 && <span>{sizeOf(progress.done, progress.total)}</span>}
          {progress.speed > 0 && <span>{speed(progress.speed)}</span>}
        </span>
      )}
    </button>
  );
}

const text = (value: unknown) => (Array.isArray(value) ? value.join(", ") : value ? String(value) : "");

function Page({ game }: { game: Detail }) {
  const loading = useApp((s) => s.loading.includes(game.Id));
  const [tones, setTones] = useState<PictureTones>({});
  const hero = text(game.LibHeroCache);
  const logo = text(game.LibLogoCache);
  const [unlocked, total] = [Number(game.SteamAchievementsUnlocked ?? 0), Number(game.SteamAchievementsTotal ?? 0)];
  const reviews = Number(game.SteamReviewTotal ?? 0);
  const discount = text(game.PriceDiscount);
  const original = date(game.OriginalReleaseDate);
  const media = Array.isArray(game.Media) && game.Media.length > 0;
  const series = useMemo(() => timeline(game).length > 0, [game]);
  const links = [["Website", game.OfficialWebsiteUrl], ["Steam", game.SteamPageUrl], ["RAWG", game.RawgUrl], ["IGDB", game.IgdbUrl], ["HowLongToBeat", game.HltbUrl]];
  return (
    <article class="facts-page h-full bg-canvas">
      <section class="relative h-3/5 overflow-hidden">
        {hero && (
          <img src={hero} onLoad={(e) => setTones(e as PictureTones)} class="absolute inset-0 h-full w-full object-cover object-bottom" />
        )}
        <div
          class="pointer-events-none absolute inset-x-0 top-0 h-16 bg-linear-to-b from-canvas to-transparent transition-opacity duration-[220ms]"
          style={{ opacity: shade(tones.top, 0.85) }}
        />
        <div
          class="pointer-events-none absolute right-0 bottom-0 size-40 transition-opacity duration-[220ms]"
          style={{
            opacity: shade(tones.corner, 0.9),
            background: "radial-gradient(circle at 100% 100%, var(--canvas), transparent 70%)",
          }}
        />
        {!logo && !game.HeroNamesGame && !loading && <div class="pointer-events-none absolute inset-y-0 left-0 w-3/5 bg-linear-to-r from-play to-transparent" />}
        <div class="hero-title absolute flex items-center">
          {logo ? (
            <img src={logo} data-trim class="h-full w-full object-contain object-left" />
          ) : (
            !game.HeroNamesGame && <h1 data-own class="text-[42px] leading-[50px] font-bold tracking-[-0.63px]">{game.Name}</h1>
          )}
        </div>
        <div class="absolute bottom-5 left-5 flex items-center gap-3">
          <PlayButton game={game} />
          {!!game.IsSteamFamily && (
            <span class="flex h-8 items-center gap-2 rounded-full bg-[#101012cc] px-3 text-[13px] font-semibold text-white">
              <UsersRound size={14} strokeWidth={2} />
              Steam family
            </span>
          )}
        </div>
        <IconButton
          icon={Wrench}
          label="Game settings"
          size={18}
          pulse
          class="absolute right-4 bottom-[15px] size-9"
          onClick={() => set((s) => ({ overlay: s.overlay === "settings" ? null : "settings" }))}
        />
        {loading && (
          <div class="absolute inset-x-0 bottom-0">
            <Hairline share={null} />
          </div>
        )}
      </section>
      <section class="facts h-2/5 pt-[13px] pr-[15px] pb-5 pl-[21px]">
        <div class="facts-side">
          {loading && !game.Publisher && <span class="text-[13px] leading-[18px] text-muted">Loading details</span>}
          <Fact label="Publisher" own>{text(game.Publisher)}</Fact>
          <Fact label="Developer" own>{text(game.Developer)}</Fact>
          <Fact label="Genre" class="from-800">{text(game.Genres)}</Fact>
          <Fact label="Themes" class="from-1000">{text(game.Themes)}</Fact>
          <Fact label="Game Modes" class="from-920">{text(game.GameModes)}</Fact>
          <Fact label="Age Rating">{text(game.AgeRating)}</Fact>
          <Fact label="Release Date">
            {date(game.ReleaseDate) && (
              <>
                {date(game.ReleaseDate)}
                {original && original !== date(game.ReleaseDate) && <small class="ml-2 text-[12px] text-muted">originally {original}</small>}
              </>
            )}
          </Fact>
          <Fact label="Price">
            {text(game.Price) && (
              <span class="flex items-baseline gap-2">
                {text(game.Price)}
                {discount && <small class="text-[12px] font-semibold text-muted">{discount}</small>}
              </span>
            )}
          </Fact>
        </div>
        <div class="facts-main">
          {total > 0 && (
            <div class="flex flex-col gap-1">
              <div class="flex items-center justify-between gap-3">
                <span class="text-[13px] leading-[18px] text-muted">Steam Achievements</span>
                <span class="text-[15px] leading-5 font-semibold">{`${unlocked} / ${total}`}</span>
              </div>
              <Hairline share={(unlocked / total) * 100} />
            </div>
          )}
          <Fact label="Steam Reviews">
            {text(game.SteamReviewSummary) && (
              <span class="flex items-baseline gap-2">
                {text(game.SteamReviewSummary)}
                {reviews > 0 && <small class="text-[12px] font-semibold text-muted">{count(reviews)} reviews</small>}
              </span>
            )}
          </Fact>
          <div class="flex gap-10 whitespace-nowrap">
            <Fact label="Main Story">{playtime(game.TimeToCompleteMainStory)}</Fact>
            <Fact label="Completionist">{playtime(game.TimeToCompleteCompletionist)}</Fact>
            <Fact label="Controller">
              {controller(game) && (
                <span class="flex items-baseline gap-2">
                  {controller(game)}
                  {!!game.IsControllerRecommended && <small class="text-[12px] font-semibold text-muted">Recommended</small>}
                </span>
              )}
            </Fact>
          </div>
          <Fact label="Description" class="max-w-[440px]" own>{text(game.Description)}</Fact>
        </div>
        <div class="facts-links">
          <div class="flex gap-2 pt-1 pb-1">
            {platforms(game.Platforms).map(({ file, name }) => (
              <img key={name} src={`Platforms/${file}`} aria-label={name} class="size-[22px] object-contain" />
            ))}
          </div>
          {links.map(([name, address]) => !!address && (
            <button key={text(name)} class="font-semibold underline underline-offset-2 transition-colors duration-150 hover:text-primary" onClick={() => openLink(text(address))}>
              {text(name)}
            </button>
          ))}
          {media && <PageLink onClick={() => set({ overlay: "media" })}>Media</PageLink>}
          {series && <PageLink onClick={() => set({ overlay: "franchise" })}>Franchise</PageLink>}
        </div>
      </section>
    </article>
  );
}

const PageLink = (props: { onClick: () => void; children: ComponentChildren }) => (
  <button class="text-muted transition-colors duration-150 hover:text-ink" onClick={props.onClick}>{props.children}</button>
);

function Fact(props: { label: string; class?: string; own?: boolean; children: ComponentChildren }) {
  if (!props.children) return null;
  return (
    <div class={props.class}>
      <div class="text-[13px] leading-[18px] text-muted">{props.label}</div>
      <div data-own={props.own} class="text-[15px] leading-5 font-semibold">{props.children}</div>
    </div>
  );
}
