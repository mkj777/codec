import { FolderOpen, Plus, UsersRound } from "lucide-preact";
import { useEffect, useMemo, useRef, useState } from "react";
import { EpicMark, RiotMark, SteamMark } from "./marks";
import { tally } from "./shelf";
import { configure, type Game, scan, set, useApp, useFound } from "./store";

const FLIGHT = 1150;
const EVERY = 125;
/** Where covers come to stand in the crate, in the order they are filled. */
const SLOTS = [
  { x: 0, y: 0, tilt: 1 },
  { x: -112, y: 14, tilt: -11 },
  { x: 57, y: 4, tilt: 6 },
  { x: -56, y: 3, tilt: -5 },
  { x: 113, y: 15, tilt: 12 },
];

/** The first start: a greeting, then the scan with every found cover dropping into the crate. */
export function Welcome() {
  const step = useApp((s) => s.welcome);
  const arrived = useApp((s) => s.arrived);
  const begin = () => {
    set({ welcome: "scanning" });
    scan();
  };
  return (
    <div class="absolute inset-0 bg-canvas" data-window="drag">
      {step === "hello" ? (
        <div class={`flex h-full items-center justify-between px-20 ${arrived ? "arrive" : ""}`}>
          <div class="flex flex-col items-start gap-5">
            <h1 class="text-[48px] leading-[58px] font-bold tracking-[-0.72px]">
              Welcome to your new
              <br />
              Game Library.
            </h1>
            <p class="w-[330px] text-[16px] leading-[25px] text-muted">Sundown finds all your games and keeps track of them for you, wherever they live.</p>
            <Begin onClick={begin}>Begin</Begin>
          </div>
          <img src="shrimpSleep.png" class="h-[216px] w-72 object-contain" />
        </div>
      ) : (
        <Scan />
      )}
    </div>
  );
}

const Begin = (props: { onClick: () => void; children: string }) => (
  <button
    data-window="page"
    onClick={props.onClick}
    class="h-11 rounded-full bg-primary px-9 text-[14.5px] font-bold text-on-primary transition-[opacity,transform] duration-150 hover:opacity-90 active:scale-[0.985]"
  >
    {props.children}
  </button>
);

function Scan() {
  const importing = useApp((s) => s.importing);
  const games = useFound();
  const [started, setStarted] = useState(false);
  useEffect(() => {
    if (importing.active) setStarted(true);
  }, [importing.active]);
  const over = started && !importing.active;
  const failed = over && importing.outcome === "Stopped";
  const activity = importing.left ? "Adding games" : importing.scanning || !started ? "Looking for games" : "Finishing up";
  const finish = () => {
    configure({
      OnboardingCompleted: true,
      ScanOnStartup: true,
      LaunchSteamSilent: true,
    });
    set({ welcome: null });
  };
  const here = games.filter((g) => g.installed).length;
  return (
    <div class="flex h-full flex-col items-center justify-center overflow-hidden">
      <Crate games={games} flows={!over} />
      <h1 class="mt-8 text-[28px] leading-9 font-bold">{failed ? "The scan failed." : over ? "Your shelf is ready." : "Finding your games"}</h1>
      <p class="mt-1 h-6 text-[15px] leading-6 text-muted">
        {games.length > 0 && `${here} installed${here < games.length ? `, ${games.length - here} not installed` : ""}`}
      </p>
      <Sources games={games} />
      <div class="mt-7 flex h-11 flex-col items-center justify-center gap-3">
        {over ? (
          <Begin onClick={failed ? scan : finish}>{failed ? "Try again" : "Open library"}</Begin>
        ) : (
          <>
            <span class="text-[13px] leading-4 text-muted">{activity}</span>
            <div class="h-[2px] w-[190px] overflow-hidden rounded-full bg-wash">
              <span class="seek block h-full w-1/3 bg-primary" />
            </div>
          </>
        )}
      </div>
    </div>
  );
}

const ICONS: Record<string, () => preact.JSX.Element> = {
  Steam: () => <SteamMark size={18} />,
  "Steam family": () => <UsersRound size={18} strokeWidth={1.75} />,
  "Epic Games": () => <EpicMark size={18} />,
  "Riot Games": () => <RiotMark size={18} />,
  "Added manually": () => <Plus size={18} strokeWidth={1.75} />,
  "Folders on this PC": () => <FolderOpen size={18} strokeWidth={1.75} />,
};

/** One column for each place games came from. Keeps its height while it is empty, so that nothing moves. */
function Sources({ games }: { games: Game[] }) {
  const rows = useMemo(() => tally(games), [games]);
  return (
    <div class="mt-7 flex h-[122px] justify-center">
      {rows.map(({ place, here, away }, i) => (
        <div key={place} class={`source flex w-[152px] flex-col px-5 ${i ? "border-l border-line" : ""}`}>
          <span class="flex items-center gap-2 text-[14px] leading-5 font-semibold whitespace-nowrap">
            {ICONS[place]()}
            {place === "Folders on this PC" ? "Other folders" : place}
          </span>
          <span class="mt-2 text-[36px] leading-[42px] font-bold tracking-[-0.5px]">{here + away}</span>
          <span class="mt-1 text-[14px] leading-[22px] text-ink-soft">{here} installed</span>
          {away > 0 && <span class="text-[14px] leading-[22px] text-muted">{away} not installed</span>}
        </div>
      ))}
    </div>
  );
}

type Flyer = {
  key: number;
  cover: string;
  slot: number;
  from: number;
  high: number;
};

/** Covers are thrown in from both sides without a pause: new ones first, then known ones again. A cover stays in its place until the next one lands there. */
function Crate({ games, flows }: { games: Game[]; flows: boolean }) {
  const covers = useRef<string[]>([]);
  covers.current = games.flatMap((g) => g.cover ?? []);
  const [flyers, setFlyers] = useState<Flyer[]>([]);
  useEffect(() => {
    if (!flows) return;
    const shown = new Set<string>();
    let count = 0;
    const timer = setInterval(() => {
      const all = covers.current;
      if (!all.length) return;
      let cover = all.find((c) => !shown.has(c));
      if (!cover) {
        shown.clear();
        cover = all[0];
      }
      shown.add(cover);
      const key = count++;
      const side = key % 2 ? 1 : -1;
      const flyer = {
        key,
        cover,
        slot: key % SLOTS.length,
        from: side * (innerWidth / 2 + 80),
        high: -(20 + Math.random() * 90),
      };
      setFlyers((now) => [...now, flyer]);
      setTimeout(() => setFlyers((now) => now.filter((f) => f.key >= key || f.slot !== flyer.slot)), FLIGHT);
    }, EVERY);
    return () => clearInterval(timer);
  }, [flows]);
  return (
    <div class="relative mt-10 h-[200px] w-[364px]">
      {flyers.map(({ key, cover, slot, from, high }) => {
        const { x, y, tilt } = SLOTS[slot];
        return (
          <div key={key} class="fly-across absolute top-0 left-[130px]" style={{ "--from": `${from}px`, "--to": `${x}px` }}>
            <img
              src={cover}
              class="fly-up block h-[156px] w-[104px] rounded-small object-cover"
              style={{
                "--high": `${high}px`,
                "--to": `${y}px`,
                "--spin": `${from < 0 ? -50 : 50}deg`,
                "--tilt": `${tilt}deg`,
              }}
            />
          </div>
        );
      })}
      <div class="absolute inset-x-0 bottom-0 flex h-[84px] items-center justify-center gap-2 rounded-medium border border-line-strong bg-raised text-[28px] leading-9 font-bold">
        {games.length > 0 && (
          <>
            {games.length}
            <span class="text-ink-soft">{games.length === 1 ? "game" : "games"}</span>
          </>
        )}
      </div>
    </div>
  );
}
