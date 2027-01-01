import { useEffect, useState } from "react";
import "./reset.css";
import { set, useApp } from "./store";

// Sketches for issue #239, one of them is built out later.
const VARIANT: "A" | "B" | "C" | "D" = "A";
const SLOW = 1;
const LASTS = 2600;

export function Resetting() {
  const on = useApp((s) => s.resetting);
  const [leaving, setLeaving] = useState(false);
  useEffect(() => {
    if (!on) return;
    const greet = setTimeout(() => {
      set({ welcome: "hello" });
      setLeaving(true);
    }, LASTS * SLOW);
    const done = setTimeout(() => {
      set({ resetting: false });
      setLeaving(false);
    }, (LASTS + 500) * SLOW);
    return () => {
      clearTimeout(greet);
      clearTimeout(done);
    };
  }, [on]);
  if (!on) return null;
  const Scene = { A: Horizon, B: Shelf, C: Valley, D: Word }[VARIANT];
  return (
    <div class={`dusk ${leaving ? "leaving" : ""} absolute inset-0 overflow-hidden bg-canvas`} style={{ "--k": SLOW }} data-window="drag">
      <Scene />
    </div>
  );
}

const Says = ({ children, at }: { children: string; at: string }) => (
  <p class="says absolute inset-x-0 text-center text-[15px] text-muted" style={{ top: at }}>
    {children}
  </p>
);

function Horizon() {
  return (
    <>
      <div class="absolute inset-x-0 top-0 h-[62%] overflow-hidden">
        <div class="glow absolute inset-0" />
        <div class="sun absolute bottom-[34px] left-1/2 -ml-[90px] size-[180px] rounded-full bg-primary" />
      </div>
      <div class="absolute inset-x-[18%] top-[62%] h-px bg-line-strong" />
      {[190, 156, 118, 80, 42].map((width, i) => (
        <span key={width} class="ripple absolute left-1/2 h-[3px] rounded-full bg-primary" style={{ top: `calc(62% + ${13 + i * 13}px)`, width, marginLeft: -width / 2, animationName: `ripple-${i % 2}` }} />
      ))}
      <Says at="80%">Clearing your library</Says>
    </>
  );
}

function Shelf() {
  const games = useApp((s) => s.games);
  const [covers] = useState(() => games.filter((g) => g.cover && !g.hidden).slice(0, 7));
  return (
    <>
      <div class="absolute inset-x-0 top-0 h-[66%] overflow-hidden">
        <div class="glow absolute inset-0" />
        <div class="sun late absolute bottom-[20px] left-1/2 -ml-[150px] size-[300px] rounded-full bg-primary" />
        <div class="absolute inset-x-0 bottom-0 flex items-end justify-center gap-4">
          {covers.map((game, i) => (
            <img key={game.id} src={game.cover!} class="cover-sets h-[168px] w-[112px] flex-none rounded-small object-cover" style={{ animationDelay: `${(300 + Math.abs(i - 3) * 150) * SLOW}ms` }} />
          ))}
        </div>
      </div>
      <div class="absolute inset-x-[12%] top-[66%] h-px bg-line-strong" />
      <Says at="80%">Your library goes down with the sun</Says>
    </>
  );
}

function Valley() {
  const art = "absolute inset-0 h-full w-full object-cover";
  return (
    <>
      <img src="valley.webp" class={art} />
      <div class="nightfall absolute inset-0" />
      <div class="low-sun absolute left-[58%] size-[150px] rounded-full" />
      <img src="valley-front.webp" class={art} />
      <img src="valley-front-night.webp" class={`${art} by-night`} />
      <p class="says absolute inset-x-0 top-[26%] text-center text-[26px] font-bold text-white">See you tomorrow.</p>
    </>
  );
}

function Word() {
  const letter = (text: string, away: number) => (
    <span class="letter" style={{ animationDelay: `${(900 + away * 110) * SLOW}ms` }}>
      {text}
    </span>
  );
  return (
    <>
      <div class="absolute inset-x-0 top-0 h-[60%] overflow-hidden">
        <div class="glow absolute inset-0" />
        <div class="absolute inset-x-0 bottom-0 flex items-end justify-center text-[132px] leading-[150px] font-bold">
          {letter("S", 4)}
          {letter("u", 3)}
          {letter("n", 2)}
          {letter("d", 1)}
          <span class="relative mx-[3px] h-[150px] w-[80px]">
            <span class="o-sun absolute top-[54px] left-[3px] size-[74px] rounded-full bg-primary" />
          </span>
          {letter("w", 1)}
          {letter("n", 2)}
        </div>
      </div>
      <div class="absolute inset-x-[14%] top-[60%] h-px bg-line-strong" />
      <Says at="70%">Starting over</Says>
    </>
  );
}
