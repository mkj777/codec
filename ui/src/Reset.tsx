import { useEffect, useState } from "react";
import "./reset.css";
import { set, useApp } from "./store";

// Sketches for issue #239, one of them is built out later.
const VARIANT: "A1" | "A2" | "A3" = "A1";
const SLOW = 1;
const LASTS = 2800;

const ms = (time: number) => `${Math.round(time * SLOW)}ms`;
const all = (selector: string) => [...document.querySelectorAll<HTMLElement>(selector)];
const onScreen = (element: HTMLElement) => element.getBoundingClientRect().top < innerHeight;

function play(element: HTMLElement, name: string, lasts: number, delay: number) {
  element.style.animation = `${name} ${ms(lasts)} cubic-bezier(0.5, 0, 0.75, 0) ${ms(delay)} both`;
}

/** Lets the library that is on screen leave, each sketch in its own way. */
function clear(variant: string) {
  const rail = document.getElementById("rail")!;
  const shelf = all("main")[0];
  if (variant === "A1") {
    for (const side of [rail, shelf]) play(side, "library-sets", 1100, 200);
    return;
  }
  const covers = all(".cover").filter(onScreen);
  const rows = [...rail.querySelectorAll<HTMLElement>("h2,button")].filter(onScreen);
  shelf.querySelectorAll<HTMLElement>("h2").forEach((heading) => play(heading, "leave-fade", 300, 150));
  if (variant === "A2") {
    rows.forEach((row, i) => play(row, "leave-row", 260, 150 + i * 32));
    covers.forEach((cover, i) => play(cover, "leave-cover", 360, 250 + i * 75));
    return;
  }
  rows.forEach((row, i) => play(row, "leave-fade", 260, 250 + i * 30));
  const sun = { x: innerWidth / 2, y: innerHeight * 0.62 - 124 };
  const far = covers.map((cover) => {
    const at = cover.getBoundingClientRect();
    const dx = sun.x - (at.left + at.width / 2);
    const dy = sun.y - (at.top + at.height / 2);
    return { cover, dx, dy, distance: Math.hypot(dx, dy) };
  });
  far.sort((a, b) => a.distance - b.distance);
  far.forEach(({ cover, dx, dy }, i) => {
    cover.style.setProperty("--dx", `${dx}px`);
    cover.style.setProperty("--dy", `${dy}px`);
    play(cover, "into-sun", 700, 300 + i * 40);
  });
}

export function Resetting() {
  const on = useApp((s) => s.resetting);
  const [leaving, setLeaving] = useState(false);
  useEffect(() => {
    if (!on) return;
    clear(VARIANT);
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
  return (
    <div class={`dusk ${VARIANT} ${leaving ? "leaving" : ""} absolute inset-0 overflow-hidden`} style={{ "--k": SLOW }} data-window="drag">
      {String(VARIANT) === "A1" ? <div class="ground absolute inset-x-0 top-[62%] bottom-0 bg-canvas" /> : <div class="empty absolute inset-0 bg-canvas" />}
      <div class="absolute inset-x-0 top-0 h-[62%] overflow-hidden">
        <div class="glow absolute inset-0" />
        <div class="sun absolute bottom-[34px] left-1/2 -ml-[90px] size-[180px] rounded-full bg-primary" />
      </div>
      <div class="horizon absolute inset-x-[18%] top-[62%] h-px bg-line-strong" />
      {[190, 156, 118, 80, 42].map((width, i) => (
        <span key={width} class="ripple absolute left-1/2 h-[3px] rounded-full bg-primary" style={{ top: `calc(62% + ${13 + i * 13}px)`, width, marginLeft: -width / 2 }} />
      ))}
    </div>
  );
}
