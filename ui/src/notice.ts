import { create } from "zustand";

export type Notice = {
  id: string;
  kind: "working" | "download" | "update" | "done" | "info" | "warning" | "error";
  text: string;
  detail?: string;
  /** The text or the detail names a game. */
  ownText?: boolean;
  ownDetail?: boolean;
  /** How far the work is; null while nobody knows. */
  percent?: number | null;
  added?: number;
  left?: number;
  items?: { name: string; reason: string }[];
  /** Waits for the player to close it. */
  closes?: boolean;
  /** Leaves by itself. */
  hides?: boolean;
  action?: { text: string; run: () => void };
};

const HIDE_AFTER = 4000;
const LEAVE = 260;
export const AT_ONCE = 4;
const order = ["update", "steam", "scan", "covers", "reset", "library", "action", "add", "admin"];
export const rank = (n: Notice) => order.indexOf(n.id);

export type Shown = Notice & { leaving?: boolean };
export const useNotices = create<{ notices: Shown[] }>()(() => ({ notices: [] }));
const timers = new Map<string, number>();

/** Takes away the notices of work that has ended without saying so. */
export function dismissWork(only?: string) {
  for (const { id, kind } of useNotices.getState().notices)
    if ((kind === "working" || kind === "download") && (!only || id === only)) dismiss(id);
}

export function notify(notice: Notice) {
  clearTimeout(timers.get(notice.id));
  useNotices.setState(({ notices }) => {
    const known = notices.some((n) => n.id === notice.id);
    return { notices: known ? notices.map((n) => (n.id === notice.id ? notice : n)) : [...notices, notice] };
  });
  if (notice.hides) timers.set(notice.id, setTimeout(() => dismiss(notice.id), HIDE_AFTER) as unknown as number);
}

export function dismiss(id: string) {
  if (!useNotices.getState().notices.some((n) => n.id === id && !n.leaving)) return;
  clearTimeout(timers.get(id));
  useNotices.setState(({ notices }) => ({ notices: notices.map((n) => (n.id === id ? { ...n, leaving: true } : n)) }));
  const gone = () => useNotices.setState(({ notices }) => ({ notices: notices.filter((n) => n.id !== id) }));
  timers.set(id, setTimeout(gone, LEAVE) as unknown as number);
}

export const percent = (text: string, value: number) => `${text}, ${Math.round(Math.min(100, Math.max(0, value)))}%`;
