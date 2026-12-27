import { Star, StarOff } from "lucide-preact";
import { useState } from "react";
import { MenuItem, Reveal } from "./parts";
import { set, toggleFavourite, useApp } from "./store";

const MENU = { width: 210, height: 46 };

export function ContextMenu() {
  const menu = useApp((s) => s.menu);
  const game = useApp((s) => s.games.find((g) => g.id === s.menu?.game));
  const [last, setLast] = useState({ menu, game });
  if (menu && game && (menu !== last.menu || game !== last.game)) setLast({ menu, game });
  const shown = last.game;
  const left = Math.min(last.menu?.x ?? 0, innerWidth - MENU.width - 8);
  const top = Math.min(last.menu?.y ?? 0, innerHeight - MENU.height - 8);
  return (
    <>
      {menu && <div class="absolute inset-0" onClick={() => set({ menu: null })} onContextMenu={() => set({ menu: null })} />}
      <Reveal open={!!menu} layer class="absolute" rise>
        <div class="popup menu absolute w-[210px] rounded-medium p-[6px]" style={{ left, top }}>
          {shown && (
            <MenuItem onClick={() => toggleFavourite(shown)}>
              {shown.favourite ? <StarOff size={14} strokeWidth={1.75} /> : <Star size={14} strokeWidth={1.75} />}
              {shown.favourite ? "Remove from favourites" : "Add to favourites"}
            </MenuItem>
          )}
        </div>
      </Reveal>
    </>
  );
}

export function Resetting() {
  if (!useApp((s) => s.resetting)) return null;
  return (
    <div class="absolute inset-0 flex flex-col items-center justify-center gap-1 bg-canvas">
      <h2 class="text-[24px] leading-8 font-bold">Your data is being deleted</h2>
      <p class="text-muted">Sundown will restart with a clean slate.</p>
    </div>
  );
}
