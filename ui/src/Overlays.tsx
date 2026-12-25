import { ArrowDown, ArrowUp, Star, StarOff } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useMemo, useState } from "react";
import { Chip } from "./Franchise";
import { MenuItem, Reveal } from "./parts";
import { configure, set, toggleFavourite, useApp, useReady, type View } from "./store";

const views: [View, string][] = [["all", "All"], ["installed", "Installed"], ["recent", "Recent"]];
const orders = ["Alphabetic", "Alphabetic", "Folder size", "Folder size", "Date added", "Date added"];

export function FilterPopup() {
  const { panel, view, sources } = useApp();
  const sort = useApp((s) => s.settings.SelectedSortIndex ?? 0);
  const ready = useReady();
  const known = useMemo(() => [...new Set(ready.map((g) => g.source))].sort(), [ready]);
  return (
    <>
      {panel === "filter" && <div class="absolute inset-0" onClick={() => set({ panel: null })} />}
      <Reveal
        open={panel === "filter"}
        layer
        rise
        class="popup menu absolute top-[82px] left-[201px] w-64 rounded-medium p-[6px]"
      >
        <Label>View</Label>
        {views.map(([id, name]) => (
          <MenuItem key={id} on={view === id} first={view === id} onClick={() => set({ view: id })}>
            {name}
          </MenuItem>
        ))}
        <Label>Sort</Label>
        {orders.map((name, i) => (
          <MenuItem key={i} on={sort === i} onClick={() => configure({ SelectedSortIndex: i })}>
            {name}
            {i % 2 ? <ArrowUp size={12} strokeWidth={1.75} /> : <ArrowDown size={12} strokeWidth={1.75} />}
          </MenuItem>
        ))}
        {known.length > 1 && (
          <>
            <Label>Source</Label>
            <div class="flex flex-wrap gap-[6px] px-[10px] pt-1 pb-[10px]">
              {known.map((name) => {
                const on = sources.includes(name);
                return (
                  <Chip key={name} on={on} onClick={() => set({ sources: on ? sources.filter((s) => s !== name) : [...sources, name] })}>
                    {name}
                  </Chip>
                );
              })}
            </div>
          </>
        )}
      </Reveal>
    </>
  );
}

const Label = (props: { children: ComponentChildren }) => (
  <div class="px-[10px] pt-3 pb-1 text-[12px] leading-4 text-muted first:pt-2">{props.children}</div>
);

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
      <p class="text-muted">Codec will restart with a clean slate.</p>
    </div>
  );
}
