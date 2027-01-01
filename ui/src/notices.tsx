import { Check, CircleAlert, Download, Hourglass, Info, LoaderCircle, RefreshCw, TriangleAlert, X } from "lucide-preact";
import { useEffect, useState } from "react";
import { AT_ONCE, dismiss, rank, type Shown, useNotices } from "./notice";
import { IconButton } from "./parts";

const icons = { working: LoaderCircle, download: Download, update: RefreshCw, done: Check, info: Info, warning: TriangleAlert, error: CircleAlert };

export function Notices({ inert }: { inert: boolean }) {
  const notices = useNotices((s) => s.notices);
  const shown = [...notices].sort((a, b) => rank(a) - rank(b)).slice(0, AT_ONCE);
  if (!shown.length) return null;
  return (
    <div inert={inert} class="absolute right-5 bottom-5 flex w-80 flex-col gap-2">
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
  useEffect(() => setOpen(false), [notice.items]);
  const Icon = icons[notice.kind];
  const tone = notice.kind === "error" ? "text-danger" : notice.kind === "warning" ? "text-star" : "text-muted";
  return (
    <div class={`reveal rise ${here && !notice.leaving ? "shown" : ""} popup menu relative overflow-hidden rounded-medium`}>
      <div class="flex gap-3 px-4 py-3">
        <Icon size={16} strokeWidth={1.75} class={`mt-[2px] flex-none ${tone} ${notice.kind === "working" ? "spin" : ""}`} />
        <div class="min-w-0 flex-1">
          <div data-own={notice.ownText} class="leading-5 font-semibold">{notice.text}</div>
          {notice.detail && <div data-own={notice.ownDetail} class="text-[12px] leading-[17px] text-muted">{notice.detail}</div>}
          {notice.added !== undefined && (
            <div class="flex gap-[14px] pt-[2px] text-[12px] leading-4 text-muted">
              <span class="flex items-center gap-1" aria-label="Added" data-tip="Added"><Check size={12} strokeWidth={1.75} />{notice.added}</span>
              {!!notice.left && <span class="flex items-center gap-1" aria-label="Processing" data-tip="Processing"><Hourglass size={12} strokeWidth={1.75} />{notice.left}</span>}
            </div>
          )}
          {open && notice.items && (
            <ul class="mt-2 max-h-40 space-y-2 overflow-y-auto">
              {notice.items.map((item) => (
                <li key={item.name}>
                  <div data-own class="text-[12.5px] leading-4 font-semibold">{item.name}</div>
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
