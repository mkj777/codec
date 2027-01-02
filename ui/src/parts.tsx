import type { ComponentChildren, ComponentType } from "preact";
import { ask } from "./native";
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from "react";

export function IconButton(props: {
  icon: ComponentType<{ size: number; strokeWidth: number }>;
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
      data-tip={props.label}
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

const TIP_AFTER = 450;
const TIP_LEAVES = 40;

/** Names the control under the pointer once it rests there. Controls carry their name in `data-tip`. */
export function Tip() {
  const [tip, setTip] = useState<{ text: string; x: number; y: number } | null>(null);
  useEffect(() => {
    let over: Element | null = null;
    let timer = 0;
    const wait = (run: () => void, delay: number) => {
      clearTimeout(timer);
      timer = setTimeout(run, delay) as unknown as number;
    };
    const leave = () => {
      over = null;
      setTip(null);
    };
    const onOver = (e: MouseEvent) => {
      const at = (e.target as Element).closest("[data-tip]");
      if (at === over) return over ? clearTimeout(timer) : undefined;
      if (over) leave();
      over = at;
      if (!at) return clearTimeout(timer);
      wait(() => {
        const box = at.getBoundingClientRect();
        const text = at.getAttribute("data-tip") ?? "";
        const half = text.length * 3.4 + 16;
        const x = Math.min(innerWidth - half, Math.max(half, box.left + box.width / 2));
        const y = box.bottom + 32 > innerHeight ? box.top - 30 : box.bottom + 6;
        if (text) setTip({ text, x, y });
      }, TIP_AFTER);
    };
    const onOut = () => over && wait(leave, TIP_LEAVES);
    const onDown = () => {
      clearTimeout(timer);
      setTip(null);
    };
    document.addEventListener("mouseover", onOver);
    document.addEventListener("mouseout", onOut);
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onDown);
    return () => {
      clearTimeout(timer);
      document.removeEventListener("mouseover", onOver);
      document.removeEventListener("mouseout", onOut);
      document.removeEventListener("mousedown", onDown);
      document.removeEventListener("keydown", onDown);
    };
  }, []);
  if (!tip) return null;
  return (
    <div class="pointer-events-none absolute top-0 left-0" style={{ transform: `translate(${Math.round(tip.x)}px, ${Math.round(tip.y)}px)` }}>
      <div class="tip popup menu -translate-x-1/2 rounded-small px-2 py-[3px] text-[12px] leading-4 whitespace-nowrap text-ink">{tip.text}</div>
    </div>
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
export const MenuItem = (props: { on?: boolean; first?: boolean; onClick: () => void; children: ComponentChildren }) => (
  <button
    data-first={props.first || undefined}
    onClick={props.onClick}
    class={`flex h-8 w-full items-center gap-2 rounded-small px-[10px] transition-colors duration-[140ms] ${
      props.on ? "bg-wash-selected font-semibold text-ink" : "text-muted hover:bg-wash hover:text-ink"
    }`}
  >
    {props.children}
  </button>
);

/** The colours of everything that is pressed: the one next step, any other, and what cannot be undone. */
export const looks = {
  primary: "bg-primary text-on-primary hover:opacity-90",
  quiet: "bg-wash text-ink-soft hover:bg-wash-press hover:text-ink",
  danger: "bg-danger-fill text-ink hover:opacity-90",
  warning: "bg-wash text-danger",
};

export function Button(props: { kind?: "primary" | "quiet" | "danger"; disabled?: boolean; first?: boolean; onClick: (e: MouseEvent) => void; children: ComponentChildren }) {
  return (
    <button
      disabled={props.disabled}
      data-first={props.first || undefined}
      onClick={props.onClick}
      class={`flex h-8 min-w-[76px] flex-none items-center justify-center gap-2 rounded-small px-3 text-[13px] font-semibold whitespace-nowrap transition-[color,background-color,opacity] duration-150 active:opacity-80 disabled:opacity-40 ${looks[props.kind ?? "quiet"]}`}
    >
      {props.children}
    </button>
  );
}

/**
 * Keeps the children of something that is on its way out until it has left.
 * A layer takes the keyboard, on `data-first` or its first button, and hands it back when it closes.
 */
export function Reveal(props: { open: boolean; layer?: boolean; rise?: boolean; from?: "right"; inert?: boolean; class?: string; children: ComponentChildren }) {
  const box = useRef<HTMLDivElement>(null);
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
  useEffect(() => {
    if (!props.layer || !shown) return;
    const before = document.activeElement as HTMLElement;
    (box.current?.querySelector<HTMLElement>("[data-first]") ?? box.current?.querySelector("button"))?.focus();
    return () => {
      const at = document.activeElement;
      if (before !== document.body && before.isConnected && (at === document.body || box.current?.contains(at))) before.focus();
    };
  }, [shown]);
  if (!present) return null;
  return (
    <div
      ref={box}
      data-layer={props.layer && shown ? "" : undefined}
      class={`reveal ${props.rise ? "rise" : ""} ${props.from ? "drawer" : ""} ${shown ? "shown" : ""} ${props.class ?? ""}`}
      inert={props.inert}
    >
      {props.children}
    </div>
  );
}

/** Progress as a line one pixel high: filled from the left, or sweeping while nobody knows how far it is. */
export const Hairline = (props: { share: number | null; class?: string }) => (
  <div class={`relative h-px overflow-hidden bg-line ${props.class ?? ""}`}>
    {props.share === null ? (
      <span class="sweeping absolute inset-y-0 left-0 w-2/5" />
    ) : (
      <span class="absolute inset-y-0 left-0 bg-primary transition-[width] duration-200" style={{ width: `${props.share}%` }} />
    )}
  </div>
);

/** An element that is handed another game drops the focus, so that Enter does not open that one. */
export function useDropsFocus<T extends HTMLElement>(id: string) {
  const ref = useRef<T>(null);
  useLayoutEffect(
    () => () => {
      const at = document.activeElement as HTMLElement | null;
      if (ref.current?.contains(at)) at?.blur();
    },
    [id],
  );
  return ref;
}

/**
 * Which rows of a long list are near enough to the viewport to exist. `lead` is what stands above the first. Keyed by
 * its `slot`, a row that comes into view takes over the elements of one that left, which is much cheaper than new ones.
 */
export function useWindowed(rows: number, height: number, overscan: number, lead = 0) {
  const ref = useRef<HTMLDivElement>(null);
  const [range, setRange] = useState({ first: 0, last: 0, width: 0, slots: 1 });
  const measure = useCallback(() => {
    const box = ref.current;
    if (!box) return;
    const first = Math.max(0, Math.floor((box.scrollTop - lead) / height) - overscan);
    const last = Math.min(rows, Math.ceil((box.scrollTop + box.clientHeight - lead) / height) + overscan);
    const width = box.clientWidth;
    // The elements of a row that left soon stand for another one, which Enter must not open.
    const at = document.activeElement as HTMLElement | null;
    if (at && at !== box && box.contains(at)) {
      const [row, view] = [at.getBoundingClientRect(), box.getBoundingClientRect()];
      if (row.bottom < view.top - height * overscan || row.top > view.bottom + height * overscan) at.blur();
    }
    const slots = Math.ceil(box.clientHeight / height) + 1 + overscan * 2;
    setRange((r) => (r.first === first && r.last === last && r.width === width && r.slots === slots ? r : { first, last, width, slots }));
  }, [rows, height, overscan, lead]);
  const latest = useRef(measure);
  useLayoutEffect(() => {
    latest.current = measure;
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(ref.current!);
    return () => observer.disconnect();
  }, [measure]);
  // A mouse on the scroll bar reports up to a thousand places a second, and only the one of the next frame is seen.
  const frame = useRef(0);
  useEffect(() => () => cancelAnimationFrame(frame.current), []);
  const onScroll = () => {
    frame.current ||= requestAnimationFrame(() => {
      frame.current = 0;
      latest.current();
    });
  };
  return { ref, onScroll, ...range, slot: (row: number) => row % range.slots };
}
