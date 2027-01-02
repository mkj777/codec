import { useEffect, useMemo, useRef, useState } from "react";
import { tally } from "./shelf";
import { configure, type Game, scan, set, useApp, useFound } from "./store";

const FLIGHT = 720;
const IN_THE_AIR = 3;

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
            <p class="w-[330px] text-[16px] leading-[25px] text-muted">
              Sundown finds all your games and keeps track of them for you, wherever they live.
            </p>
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
    configure({ OnboardingCompleted: true, ScanOnStartup: true, LaunchSteamSilent: true });
    set({ welcome: null });
  };
  return (
    <div class="flex h-full flex-col items-center justify-center gap-4">
      <h1 class="text-[28px] leading-9 font-bold">{failed ? "The scan failed." : over ? "Your shelf is ready." : "Finding your games"}</h1>
      <div class={`h-[2px] w-[190px] overflow-hidden rounded-full bg-wash transition-opacity duration-200 ${over ? "opacity-0" : ""}`}>
        <span class="seek block h-full w-1/3 bg-primary" />
      </div>
      <Crate games={games} />
      <span class="text-[15px]">{games.length === 1 ? "1 game added" : `${games.length} games added`}</span>
      <Tally games={games} />
      <span class="h-4 text-[12px] leading-4 text-muted">{over ? "" : activity}</span>
      <div class="h-11">{over && <Begin onClick={failed ? scan : finish}>{failed ? "Try again" : "Open library"}</Begin>}</div>
    </div>
  );
}

/** Keeps the room of a full table, so that nothing moves when a launcher joins. */
function Tally({ games }: { games: Game[] }) {
  const rows = useMemo(() => tally(games), [games]);
  const sum = (of: "here" | "away") => rows.reduce((all, row) => all + row[of], 0);
  return (
    <div class="h-[177px] w-[380px] text-[13px] leading-[22px]">
      {rows.length > 0 && (
        <div class="grid grid-cols-[1fr_84px_108px] text-right">
          <span />
          <span class="text-muted">Installed</span>
          <span class="text-muted">Not installed</span>
          {[...rows, ...(rows.length > 1 ? [{ place: "Total", here: sum("here"), away: sum("away") }] : [])].map((row) => (
            <Line key={row.place} {...row} />
          ))}
        </div>
      )}
    </div>
  );
}

const Line = (props: { place: string; here: number; away: number }) => {
  const look = props.place === "Total" ? "border-t border-line font-semibold" : "";
  return (
    <>
      <span class={`text-left ${look}`}>{props.place}</span>
      <span class={look}>{props.here || "–"}</span>
      <span class={look}>{props.away || "–"}</span>
    </>
  );
};

/** Never more than a few covers in the air; games that find no free one are only counted. */
function Crate({ games }: { games: Game[] }) {
  const seen = useRef(new Set<string>());
  const [flying, setFlying] = useState<{ game: Game; key: number; from: number }[]>([]);
  useEffect(() => {
    const fresh = games.filter((g) => g.cover && !seen.current.has(g.id));
    for (const game of fresh) {
      seen.current.add(game.id);
      setFlying((all) => {
        if (all.length >= IN_THE_AIR) return all;
        const key = Math.random();
        setTimeout(() => setFlying((now) => now.filter((f) => f.key !== key)), FLIGHT);
        return [...all, { game, key, from: (seen.current.size % 3) - 1 }];
      });
    }
  }, [games]);
  return (
    <div class="relative h-[196px] w-60">
      {flying.map(({ game, key, from }) => (
        <img key={key} src={game.cover!} class="flyer absolute top-0 left-[94px] h-[78px] w-[52px] rounded-[4px] object-cover" style={{ "--from": `${from * 70}px` }} />
      ))}
      <div class={`absolute bottom-0 left-[37px] h-[70px] w-[166px] rounded-small border border-line-strong bg-raised ${flying.length ? "settle" : ""}`}>
        <div class="absolute inset-x-[14px] top-[23px] h-px bg-line" />
        <div class="absolute inset-x-[14px] top-[46px] h-px bg-line" />
      </div>
    </div>
  );
}
