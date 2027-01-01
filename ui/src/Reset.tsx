import { useEffect, useState } from "react";
import { tell } from "./native";
import { useApp } from "./store";

/** The shelf gets this long to empty before the sun goes down. */
const EMPTYING = 1600;
const SETTING = 1200;
const STILL = 450;

const RIPPLES = [190, 156, 118, 80, 42];

/** Sends off what is on screen, one piece after the other, and returns how to bring it back. */
function clear() {
  const rail = document.getElementById("rail")!;
  const shelf = document.querySelector<HTMLElement>("main")!;
  const gone: HTMLElement[] = [];
  const leave = (root: HTMLElement, selector: string, name: string, lasts: number, from: number, step: number, within: number) => {
    const seen = [...root.querySelectorAll<HTMLElement>(selector)].filter((e) => e.getBoundingClientRect().top < innerHeight);
    const apart = Math.min(step, within / Math.max(1, seen.length));
    seen.forEach((element, i) => {
      element.style.animation = `${name} ${lasts}ms cubic-bezier(0.5, 0, 0.75, 0) ${Math.round(from + i * apart)}ms both`;
      gone.push(element);
    });
  };
  leave(shelf, "h2", "leave-fade", 300, 150, 0, 0);
  leave(rail, "h2,button", "leave-row", 260, 150, 32, 800);
  leave(shelf, ".cover", "leave-cover", 360, 250, 75, 950);
  return () => gone.forEach((element) => (element.style.animation = "come-back 0.22s ease-out"));
}

export function Resetting() {
  return useApp((s) => s.resetting) ? <Sunset /> : null;
}

/** The library leaves and the sun sets, for as long as the deletion takes. Then the interface starts anew. */
function Sunset() {
  const erased = useApp((s) => s.erased);
  const still = useApp((s) => s.still);
  const [emptied, setEmptied] = useState(false);
  const setting = emptied && erased;
  useEffect(() => {
    const restore = still ? undefined : clear();
    const timer = setTimeout(() => setEmptied(true), still ? STILL : EMPTYING);
    return () => {
      clearTimeout(timer);
      restore?.();
    };
  }, []);
  useEffect(() => {
    if (!setting) return;
    const timer = setTimeout(() => tell("start-over"), still ? 0 : SETTING);
    return () => clearTimeout(timer);
  }, [setting]);
  return (
    <div role="status" aria-label="Resetting Sundown" class={`dusk ${setting ? "setting" : ""} absolute inset-0 overflow-hidden`} data-window="drag">
      <div class="empty absolute inset-0 bg-canvas" />
      <div class="absolute inset-x-0 top-0 h-[62%] overflow-hidden">
        <div class="glow absolute inset-0" />
        <div class="sun absolute bottom-[34px] left-1/2 -ml-[90px] size-[180px] rounded-full bg-primary" />
      </div>
      <div class="horizon absolute inset-x-[18%] top-[62%] h-px bg-line-strong" />
      {RIPPLES.map((width, i) => (
        <span key={width} class="ripple absolute left-1/2 h-[3px] rounded-full bg-primary" style={{ top: `calc(62% + ${13 + i * 13}px)`, width, marginLeft: -width / 2 }} />
      ))}
    </div>
  );
}
