import type { LucideIcon } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { ask } from "./native";
import { useCallback, useLayoutEffect, useRef, useState } from "react";

export function IconButton(props: {
  icon: LucideIcon;
  label: string;
  size?: number;
  class?: string;
  pulse?: boolean;
  onClick?: (e: MouseEvent) => void;
}) {
  const Icon = props.icon;
  const [pulse, answer] = usePulse();
  return (
    <button
      aria-label={props.label}
      onClick={(e) => {
        if (props.pulse) answer();
        props.onClick?.(e);
      }}
      class={`flex items-center justify-center rounded-small transition-colors duration-150 hover:bg-wash active:bg-wash-press ${pulse} ${props.class ?? "h-[26px] w-7"}`}
    >
      <Icon size={props.size ?? 16} strokeWidth={1.75} />
    </button>
  );
}

/** A class that plays a short overshoot, and the call that starts it. */
export function usePulse() {
  const [count, setCount] = useState(0);
  return [count ? `pulse-${count % 2}` : "", () => setCount((n) => n + 1)] as const;
}

export const openLink = (address: string) => {
  if (!ask("open", address) && !globalThis.native) open(address);
};

/** A full-width row that does one thing, as in menus. */
export const MenuItem = (props: { on?: boolean; onClick: () => void; children: ComponentChildren }) => (
  <button
    onClick={props.onClick}
    class={`flex h-[31px] w-full items-center gap-2 rounded-small px-2 transition-colors duration-[140ms] ${
      props.on ? "bg-wash-selected font-semibold text-ink" : "text-muted hover:bg-wash hover:text-ink"
    }`}
  >
    {props.children}
  </button>
);

export function Button(props: { kind?: "primary" | "ghost" | "text"; disabled?: boolean; onClick: () => void; children: ComponentChildren }) {
  const looks = {
    primary: "bg-primary px-4 text-on-primary hover:opacity-90",
    ghost: "border border-line px-3 text-ink-soft hover:border-line-strong hover:bg-wash hover:text-ink",
    text: "px-2 text-muted hover:text-ink",
  };
  return (
    <button
      disabled={props.disabled}
      onClick={props.onClick}
      class={`flex h-8 flex-none items-center justify-center gap-2 rounded-small text-[13px] font-semibold whitespace-nowrap transition-[color,background-color,border-color,opacity] duration-150 active:opacity-80 disabled:opacity-40 ${looks[props.kind ?? "ghost"]}`}
    >
      {props.children}
    </button>
  );
}

/** Keeps the children of something that is on its way out until it has left. */
export function Reveal(props: { open: boolean; rise?: boolean; from?: "right"; class?: string; children: ComponentChildren }) {
  const [present, setPresent] = useState(props.open);
  const [shown, setShown] = useState(false);
  useLayoutEffect(() => {
    if (props.open) {
      setPresent(true);
      const frame = requestAnimationFrame(() => setShown(true));
      return () => cancelAnimationFrame(frame);
    }
    setShown(false);
    const timer = setTimeout(() => setPresent(false), 240);
    return () => clearTimeout(timer);
  }, [props.open]);
  if (!present) return null;
  return (
    <div class={`reveal ${props.rise ? "rise" : ""} ${props.from ? "drawer" : ""} ${shown ? "shown" : ""} ${props.class ?? ""}`}>{props.children}</div>
  );
}

/** Which rows of a long list are near enough to the viewport to exist. */
export function useWindowed(rows: number, height: number, overscan: number) {
  const ref = useRef<HTMLDivElement>(null);
  const [range, setRange] = useState({ first: 0, last: 0, width: 0 });
  const measure = useCallback(() => {
    const box = ref.current;
    if (!box) return;
    const first = Math.max(0, Math.floor(box.scrollTop / height) - overscan);
    const last = Math.min(rows, Math.ceil((box.scrollTop + box.clientHeight) / height) + overscan);
    const width = box.clientWidth;
    setRange((r) => (r.first === first && r.last === last && r.width === width ? r : { first, last, width }));
  }, [rows, height, overscan]);
  useLayoutEffect(() => {
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(ref.current!);
    return () => observer.disconnect();
  }, [measure]);
  return { ref, onScroll: measure, ...range };
}
