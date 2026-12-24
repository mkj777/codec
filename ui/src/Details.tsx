import { LoaderCircle, Play, Settings } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useEffect, useState } from "react";
import type { PictureTones } from "./native";
import { IconButton, Reveal, usePulse } from "./parts";
import { type Game, useApp } from "./store";

export function Details() {
  const game = useApp((s) => s.games.find((g) => g.id === s.game));
  const [last, setLast] = useState<Game>();
  if (game && game !== last) setLast(game);
  const shown = game ?? last;
  return (
    <Reveal open={!!game} class="absolute inset-0">
      {shown && <Page key={shown.id} game={shown} />}
    </Reveal>
  );
}

/** Bright art gets a shade so the icons on it stay readable, dark art gets none. */
const shade = (light = 0, strongest: number) =>
  Math.min(1, Math.max(0, (light - 0.22) / 0.4)) * strongest;

function Page({ game }: { game: Game }) {
  const [tones, setTones] = useState<PictureTones>({});
  const [pulse, answer] = usePulse();
  const [starting, setStarting] = useState(false);
  useEffect(() => {
    if (!starting) return;
    const timer = setTimeout(() => setStarting(false), 2600);
    return () => clearTimeout(timer);
  }, [starting]);
  return (
    <article class="h-full bg-canvas">
      <section class="relative h-3/5 overflow-hidden">
        {game.hero && (
          <img
            src={game.hero}
            onLoad={(e) => setTones(e as PictureTones)}
            class="absolute inset-0 h-full w-full object-cover object-bottom"
          />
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
        <div class="hero-title absolute flex items-center">
          {game.logo ? (
            <img src={game.logo} data-trim class="h-full w-full object-contain object-left" />
          ) : (
            <h1 class="text-[42px] leading-[50px] font-bold tracking-[-0.63px]">{game.name}</h1>
          )}
        </div>
        <button
          onClick={() => {
            answer();
            setStarting(true);
          }}
          class={`${pulse} play absolute bottom-[22px] left-5 flex h-[58px] min-w-[170px] items-center justify-center gap-[10px] rounded-full border-2 border-line-art bg-play px-8 text-[17px] font-bold tracking-[1.2px]`}
        >
          {starting ? <LoaderCircle size={16} strokeWidth={1.75} class="spin" /> : <Play size={16} strokeWidth={1.75} />}
          {game.installed ? (starting ? "LAUNCHING" : "PLAY") : starting ? "REQUESTING" : "INSTALL"}
        </button>
        <IconButton icon={Settings} label="Game settings" size={18} pulse class="absolute right-4 bottom-[15px] size-9" />
      </section>
      <section class="flex h-2/5 gap-8 overflow-hidden pt-[13px] pr-[15px] pb-5 pl-[21px]">
        <div class="w-[268px] flex-none space-y-[7px]">
          <Fact label="Publisher">{game.publisher}</Fact>
          <Fact label="Developer">{game.developer}</Fact>
          <Fact label="Genre">{game.genres.join(", ")}</Fact>
          <Fact label="Release Date">{game.released}</Fact>
          <Fact label="Price">
            {game.price && (
              <span class="flex items-baseline gap-2">
                {game.price}
                {game.discount > 0 && <small class="text-[12px] font-semibold text-muted">({game.discount}% off {game.fullPrice})</small>}
              </span>
            )}
          </Fact>
        </div>
        <div class="min-w-0 flex-1 space-y-[7px]">
          <Fact label="Steam Achievements">{game.achievements ? `${Math.round(game.achievements * Math.min(0.94, game.hours / 110))} / ${game.achievements}` : null}</Fact>
          <div class="flex gap-10 whitespace-nowrap">
            <Fact label="Main Story">{hours(game.mainStory)}</Fact>
            <Fact label="Completionist">{hours(game.completionist)}</Fact>
            <Fact label="Played">{hours(game.hours)}</Fact>
          </div>
          <Fact label="Description" class="max-w-[440px]">{game.description}</Fact>
        </div>
        <div class="flex w-[150px] flex-none flex-col items-end gap-[4px] text-[14px]">
          <div class="flex gap-2 pt-1 pb-1">
            {Object.keys(platforms).filter((name) => game.platforms.includes(name)).map((name) => (
              <img key={name} src={`Platforms/${platforms[name]}`} class="size-[22px] object-contain" />
            ))}
          </div>
          {["Website", game.source === "Steam" ? "Steam" : null, "IGDB", "HowLongToBeat"].map(
            (name) => name && <span key={name} class="font-semibold underline underline-offset-2 hover:text-primary">{name}</span>,
          )}
          <span class="text-muted hover:text-ink">Media</span>
          <span class="text-muted hover:text-ink">Franchise</span>
        </div>
      </section>
    </article>
  );
}

const platforms: Record<string, string> = {
  windows: "windows_logo.png",
  playstation: "playstation_logo.png",
  xbox: "xbox_logo.png",
  switch: "NintendoSwitch_logo.png",
  mac: "MacOS_logo.png",
  linux: "linux_logo.png",
};
const hours = (value: number) => (value ? `${value} Hours` : null);

function Fact(props: { label: string; class?: string; children: ComponentChildren }) {
  if (!props.children) return null;
  return (
    <div class={props.class}>
      <div class="text-[13px] leading-[18px] text-muted">{props.label}</div>
      <div class="text-[15px] leading-5 font-semibold">{props.children}</div>
    </div>
  );
}
