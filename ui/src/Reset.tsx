import { useEffect, useState } from "react";
import { tell } from "./native";
import { useApp } from "./store";

/** As long as the library takes to leave. */
const EMPTYING = 2200;

/** Sends off what is on screen, one piece after the other and the sidebar last, and returns how to bring it back. */
function clear() {
  const rail = document.getElementById("rail")!;
  const shelf = document.querySelector<HTMLElement>("main")!;
  const gone: HTMLElement[] = [];
  const send = (element: HTMLElement, name: string, lasts: number, delay: number) => {
    element.style.animation = `${name} ${lasts}ms cubic-bezier(0.5, 0, 0.75, 0) ${Math.round(delay)}ms both`;
    gone.push(element);
  };
  const leave = (root: HTMLElement, selector: string, name: string, lasts: number, from: number, step: number, within: number) => {
    const seen = [...root.querySelectorAll<HTMLElement>(selector)].filter((e) => e.getBoundingClientRect().top < innerHeight);
    const apart = Math.min(step, within / Math.max(1, seen.length));
    seen.forEach((element, i) => send(element, name, lasts, from + i * apart));
  };
  leave(shelf, "h2", "leave-fade", 420, 200, 0, 0);
  leave(rail, "h2,button", "leave-row", 380, 200, 45, 1150);
  leave(shelf, ".cover", "leave-cover", 520, 350, 105, 1350);
  send(rail, "leave-side", 500, 1650);
  return () => gone.forEach((element) => (element.style.animation = "come-back 0.22s ease-out"));
}

export function Resetting() {
  return useApp((s) => s.resetting) ? <Leaving /> : null;
}

/** The greeting follows once the library has left and everything is deleted. */
function Leaving() {
  const erased = useApp((s) => s.erased);
  const still = useApp((s) => s.still);
  const [emptied, setEmptied] = useState(still);
  useEffect(() => {
    if (still) return;
    const restore = clear();
    const timer = setTimeout(() => setEmptied(true), EMPTYING);
    return () => {
      clearTimeout(timer);
      restore();
    };
  }, []);
  useEffect(() => {
    if (emptied && erased) tell("start-over");
  }, [emptied, erased]);
  return <div role="status" aria-label="Resetting Sundown" class={`absolute inset-0 ${still ? "bg-canvas" : ""}`} data-window="drag" />;
}
