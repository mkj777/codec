import { ChevronLeft, ChevronRight, Pause, Play } from "lucide-preact";
import { useEffect, useRef, useState } from "react";
import { IconButton, openLink } from "./parts";
import { Heading } from "./popup";
import { type Detail, set } from "./store";

const isPicture = (address: string) => /\.(jpe?g|png|webp|gif)(\?|$)/i.test(address);

export function Media({ game }: { game: Detail }) {
  const all = (game.Media as string[] | null) ?? [];
  const [at, setAt] = useState(0);
  const index = Math.min(at, all.length - 1);
  const step = (by: number) => setAt((n) => (Math.min(n, all.length - 1) + by + all.length) % all.length);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "ArrowLeft") step(-1);
      else if (e.key === "ArrowRight") step(1);
    };
    addEventListener("keydown", onKey);
    return () => removeEventListener("keydown", onKey);
  }, [all.length]);
  const address = all[index];
  if (!address) return null;
  return (
    <div class="relative flex h-full items-center justify-center bg-scrim px-8 pt-11 pb-8">
      <div class="absolute inset-0" onClick={() => set({ overlay: null })} />
      <div class="popup relative flex max-h-full w-full max-w-[1180px] flex-col rounded-large">
        <Heading name="Media" label="Close media" onClose={() => set({ overlay: null })} />
        <div class={`relative mx-6 aspect-video overflow-hidden rounded-medium bg-surface ${all.length > 1 ? "" : "mb-6"}`}>
          {isPicture(address) ? (
            <img key={address} src={address} class="absolute inset-0 h-full w-full object-contain" />
          ) : (
            <Trailer key={address} address={address} />
          )}
        </div>
        {all.length > 1 && (
          <footer class="flex h-14 flex-none items-center justify-center gap-4 text-[12px] text-muted">
            <IconButton icon={ChevronLeft} label="Previous" onClick={() => step(-1)} />
            <span class="w-14 text-center">{index + 1} / {all.length}</span>
            <IconButton icon={ChevronRight} label="Next" onClick={() => step(1)} />
          </footer>
        )}
      </div>
    </div>
  );
}

/** Steam keeps every trailer as a stream that Windows and browsers can play. */
const stream = (address: string) => address.replace(/dash_\w+\.mpd/, "hls_264_master.m3u8");
const isStream = (address: string) => /\.(mpd|m3u8|mp4|webm)(\?|$)/i.test(address);
const clock = (seconds: number) => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, "0")}`;

function Trailer({ address }: { address: string }) {
  const video = useRef<HTMLVideoElement>(null);
  const [at, setAt] = useState({ time: 0, length: 0, playing: false });
  const [dragging, setDragging] = useState(false);
  useEffect(() => {
    const timer = setInterval(() => {
      const v = video.current;
      if (v) setAt({ time: v.currentTime, length: v.duration || 0, playing: !v.paused });
    }, 250);
    return () => clearInterval(timer);
  }, []);
  if (!isStream(address)) {
    return (
      <button class="absolute inset-0 flex flex-col items-center justify-center gap-3 text-muted transition-colors duration-150 hover:text-ink" onClick={() => openLink(address)}>
        <span class="flex size-16 items-center justify-center rounded-full border-2 border-line-art bg-play">
          <Play size={22} strokeWidth={1.75} />
        </span>
        Watch on YouTube
      </button>
    );
  }
  const toggle = () => {
    if (at.playing) video.current?.pause();
    else void video.current?.play();
    setAt({ ...at, playing: !at.playing });
  };
  const seek = (e: MouseEvent, bar: HTMLElement) => {
    const box = bar.getBoundingClientRect();
    const share = Math.min(1, Math.max(0, (e.clientX - box.left) / box.width));
    if (video.current && at.length) video.current.currentTime = share * at.length;
    setAt({ ...at, time: share * at.length });
  };
  const share = at.length ? `${(at.time / at.length) * 100}%` : "0%";
  return (
    <div class="absolute inset-0" onMouseUp={() => setDragging(false)}>
      <video ref={video} src={stream(address)} class="absolute inset-0 h-full w-full object-contain" />
      <button class="absolute inset-0 flex items-center justify-center" aria-label={at.playing ? "Pause" : "Play"} onClick={toggle}>
        {!at.playing && (
          <span class="flex size-16 items-center justify-center rounded-full border-2 border-line-art bg-play">
            <Play size={22} strokeWidth={1.75} />
          </span>
        )}
      </button>
      <div class="absolute inset-x-0 bottom-0 flex h-12 items-center gap-3 bg-linear-to-t from-[#000000b0] to-transparent px-4 text-[12px] text-white">
        <IconButton icon={at.playing ? Pause : Play} size={14} label={at.playing ? "Pause" : "Play"} onClick={toggle} />
        <div
          class="flex h-6 flex-1 items-center"
          onMouseDown={(e) => {
            setDragging(true);
            seek(e, e.currentTarget);
          }}
          onMouseMove={(e) => {
            if (!dragging) return;
            // The button may have been let go outside the trailer.
            if (e.buttons & 1) seek(e, e.currentTarget);
            else setDragging(false);
          }}
        >
          <div class="h-1 w-full rounded-full bg-[#ffffff40]">
            <div class="h-full rounded-full bg-white" style={{ width: share }} />
          </div>
        </div>
        <span class="w-20 text-right">{clock(at.time)} / {clock(at.length)}</span>
      </div>
    </div>
  );
}
