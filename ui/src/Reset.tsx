import { useEffect, useState } from "react";
import { tell } from "./native";
import { useApp } from "./store";

/** As long as the library takes to leave. */
const EMPTYING = 950;

/** Sends the sidebar off to the left as one and the shelf down row by row, the lowest first, and returns how to bring them back. */
function clear() {
  const gone: HTMLElement[] = [];
  const send = (element: HTMLElement, name: string, delay: number) => {
    element.style.animation = `${name} 520ms cubic-bezier(0.5, 0, 0.75, 0) ${Math.round(delay)}ms both`;
    gone.push(element);
  };
  send(document.getElementById("rail")!, "leave-side", 120);
  const shelf = document.querySelector<HTMLElement>("main")!;
  const seen = (selector: string) =>
    [...shelf.querySelectorAll<HTMLElement>(selector)]
      .map((element) => ({ element, top: Math.round(element.getBoundingClientRect().top) }))
      .filter((piece) => piece.top < innerHeight);
  const covers = seen(".cover");
  const rows = [...new Set(covers.map((cover) => cover.top))].sort((a, b) => a - b);
  const apart = Math.min(100, 300 / Math.max(1, rows.length - 1));
  for (const { element, top } of [...covers, ...seen("h2")]) {
    const row = Math.max(0, rows.findIndex((r) => r >= top));
    send(element, "leave-down", 120 + Math.max(0, rows.length - 1 - row) * apart);
  }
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
