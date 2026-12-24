import { Check, CircleAlert, Download, Hourglass, Info, LoaderCircle, RefreshCw, TriangleAlert, X } from "lucide-preact";
import { useEffect, useState } from "react";
import { create } from "zustand";
import { IconButton } from "./parts";

export type Notice = {
  id: string;
  kind: "working" | "download" | "update" | "done" | "info" | "warning" | "error";
  text: string;
  detail?: string;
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
const AT_ONCE = 4;
const order = ["update", "steam", "import", "covers", "reset", "library", "action", "add", "scan", "admin"];
const rank = (n: Notice) => order.indexOf(n.id);

type Shown = Notice & { leaving?: boolean };
const useNotices = create<{ notices: Shown[] }>()(() => ({ notices: [] }));
const timers = new Map<string, number>();

/** Takes away the notices of work that has ended without saying so. */
export function dismissWork() {
  for (const { id, kind } of useNotices.getState().notices) if (kind === "working" || kind === "download") dismiss(id);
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

const icons = { working: LoaderCircle, download: Download, update: RefreshCw, done: Check, info: Info, warning: TriangleAlert, error: CircleAlert };

export function Notices() {
  const notices = useNotices((s) => s.notices);
  const shown = [...notices].sort((a, b) => rank(a) - rank(b)).slice(0, AT_ONCE);
  if (!shown.length) return null;
  return (
    <div class="absolute right-5 bottom-5 flex w-80 flex-col gap-2">
      {notices.filter((n) => shown.includes(n)).reverse().map((n) => <Card key={n.id} notice={n} />)}
    </div>
  );
}

function Card({ notice }: { notice: Shown }) {
  const [here, setHere] = useState(false);
  const [open, setOpen] = useState(false);
  useEffect(() => {
    const frame = requestAnimationFrame(() => setHere(true));
    return () => cancelAnimationFrame(frame);
  }, []);
  const Icon = icons[notice.kind];
  const tone = notice.kind === "error" ? "text-danger" : notice.kind === "warning" ? "text-star" : "text-muted";
  return (
    <div class={`reveal rise ${here && !notice.leaving ? "shown" : ""} relative overflow-hidden rounded-medium border border-line bg-raised shadow-[0_18px_44px_#00000080]`}>
      <div class="flex gap-3 px-4 py-3">
        <Icon size={16} strokeWidth={1.75} class={`mt-[2px] flex-none ${tone} ${notice.kind === "working" ? "spin" : ""}`} />
        <div class="min-w-0 flex-1">
          <div class="leading-5 font-semibold">{notice.text}</div>
          {notice.detail && <div class="text-[12px] leading-[17px] text-muted">{notice.detail}</div>}
          {notice.added !== undefined && (
            <div class="flex gap-[14px] pt-[2px] text-[12px] leading-4 text-muted">
              <span class="flex items-center gap-1" aria-label="Added" data-tip="Added"><Check size={12} strokeWidth={1.75} />{notice.added}</span>
              {!!notice.left && <span class="flex items-center gap-1" aria-label="Processing" data-tip="Processing"><Hourglass size={12} strokeWidth={1.75} />{notice.left}</span>}
            </div>
          )}
          {open && (
            <ul class="mt-2 max-h-40 space-y-2 overflow-y-auto">
              {notice.items?.map((item) => (
                <li key={item.name}>
                  <div class="text-[12.5px] leading-4 font-semibold">{item.name}</div>
                  <div class="text-[12px] leading-4 text-muted">{item.reason}</div>
                </li>
              ))}
            </ul>
          )}
          {notice.items && (
            <button class="mt-1 text-[12px] font-semibold text-muted transition-colors duration-150 hover:text-ink" onClick={() => setOpen(!open)}>
              {open ? "Hide details" : "Show details"}
            </button>
          )}
          {notice.action && (
            <button class="mt-2 h-7 rounded-small bg-primary px-3 text-[12.5px] font-semibold text-on-primary" onClick={notice.action.run}>
              {notice.action.text}
            </button>
          )}
        </div>
        {notice.closes && <IconButton icon={X} size={14} label="Dismiss" class="-mr-2 size-6 flex-none text-muted" onClick={() => dismiss(notice.id)} />}
      </div>
      {typeof notice.percent === "number" && (
        <span class="absolute bottom-0 left-0 h-[2px] bg-primary transition-[width] duration-200" style={{ width: `${notice.percent}%` }} />
      )}
    </div>
  );
}
