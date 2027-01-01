import { Download, FolderOpen, Play, Star, StarOff } from "lucide-preact";
import { useMemo, useState } from "react";
import { ask, tell } from "./native";
import { MenuItem, Reveal } from "./parts";
import { type Detail, play, set, toggleFavourite, useApp, useLaunch } from "./store";

const MENU = { width: 210, frame: 14, row: 32 };

export function ContextMenu() {
  const menu = useApp((s) => s.menu);
  const game = useApp((s) => s.games.find((g) => g.id === s.menu?.game));
  const [last, setLast] = useState({ menu, game });
  if (menu && game && (menu !== last.menu || game !== last.game)) setLast({ menu, game });
  const shown = last.game;
  const detail = useMemo(() => (last.menu ? (ask("game", last.menu.game) as Detail | undefined) : undefined), [last.menu]);
  const launch = useLaunch(detail);
  const starts = launch === "play" || launch === "install";
  const folder = !!detail?.IsInstalled && !!detail.FolderLocation;
  const rows = 1 + Number(starts) + Number(folder);
  const left = Math.min(last.menu?.x ?? 0, innerWidth - MENU.width - 8);
  const top = Math.min(last.menu?.y ?? 0, innerHeight - (MENU.frame + rows * MENU.row) - 8);
  const pick = (act: () => void) => {
    set({ menu: null });
    act();
  };
  return (
    <>
      {menu && <div class="absolute inset-0" onClick={() => set({ menu: null })} onContextMenu={() => set({ menu: null })} />}
      <Reveal open={!!menu} layer class="absolute" rise>
        <div class="popup menu absolute w-[210px] rounded-medium p-[6px]" style={{ left, top }}>
          {shown && starts && (
            <MenuItem onClick={() => pick(() => play(shown.id))}>
              {launch === "install" ? <Download size={14} strokeWidth={1.75} /> : <Play size={14} strokeWidth={1.75} />}
              {launch === "install" ? "Install" : "Play"}
            </MenuItem>
          )}
          {shown && folder && (
            <MenuItem onClick={() => pick(() => tell("folder", shown.id))}>
              <FolderOpen size={14} strokeWidth={1.75} />
              Open folder
            </MenuItem>
          )}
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
