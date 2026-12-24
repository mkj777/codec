import { X } from "lucide-preact";
import { useMemo, useState } from "react";
import type { GameRecord } from "./native";
import { IconButton } from "./parts";
import { type Detail, set } from "./store";
import { platforms } from "./text";

type Entry = {
  IgdbId: number;
  Name: string;
  ReleaseDate: string | null;
  CategoryName: string | null;
  CoverUrl: string | null;
  IgdbCategory: number | null;
  Platforms: string[] | null;
};

const MAINLINE = 0;
const NEVER = [3, 5];
const EXTENDED = [0, 1, 2, 4, 8, 9, 10];

const filters: [string, (entry: Entry) => boolean][] = [
  ["Mainline", (e) => e.IgdbCategory === MAINLINE],
  ["Extended", (e) => e.IgdbCategory === null || EXTENDED.includes(e.IgdbCategory)],
  ["All", () => true],
];

export const timeline = (game: GameRecord) =>
  ((game.FranchiseGames as Entry[] | null) ?? [])
    .filter((e) => e.ReleaseDate && (e.IgdbCategory === null || !NEVER.includes(e.IgdbCategory)))
    .sort((a, b) => (a.ReleaseDate! < b.ReleaseDate! ? -1 : 1));

export function Franchise({ game }: { game: Detail }) {
  const all = useMemo(() => timeline(game), [game]);
  const [filter, setFilter] = useState(0);
  const shown = all.filter(filters[filter][1]);
  return (
    <div class="relative flex h-full items-center justify-center bg-scrim px-8 pt-11 pb-8">
      <div class="absolute inset-0" onClick={() => set({ overlay: null })} />
      <div class="relative flex max-h-full w-full max-w-[1180px] flex-col gap-4 rounded-large border border-line bg-raised p-5 shadow-[0_24px_60px_#00000080]">
        <header class="flex items-center gap-4">
          <h2 class="text-[18px] leading-6 font-bold">Franchise</h2>
          <div class="flex flex-1 gap-[6px]">
            {filters.map(([name, fits], i) => (
              <Chip key={name} on={i === filter} onClick={() => setFilter(i)}>{name} {all.filter(fits).length}</Chip>
            ))}
          </div>
          <IconButton icon={X} label="Close franchise" onClick={() => set({ overlay: null })} />
        </header>
        <div class="overflow-x-auto overflow-y-hidden">
          <div class="relative flex" style={{ width: shown.length * 152, height: shown.length > 1 ? 520 : 274 }}>
            <div class="absolute inset-x-0 top-[260px] h-px bg-line-strong" />
            {shown.map((entry, i) => (
              <Step key={`${entry.IgdbId}-${i}`} entry={entry} above={i % 2 === 0} />
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}

function Step({ entry, above }: { entry: Entry; above: boolean }) {
  return (
    <div class="relative h-full w-[152px] flex-none">
      <div class={`absolute inset-x-0 flex flex-col items-center gap-1 px-3 text-center ${above ? "bottom-[272px]" : "top-[272px]"}`}>
        <div class="relative h-[164px] w-[120px] overflow-hidden rounded-medium bg-surface">
          {entry.CoverUrl && <img src={entry.CoverUrl} class="absolute inset-0 h-full w-full object-cover" />}
          {!!entry.IgdbCategory && entry.CategoryName && (
            <span class="absolute bottom-[6px] left-[6px] rounded-small bg-[#101010b8] px-[6px] py-px text-[11px] leading-4 text-white capitalize">
              {entry.CategoryName.replace(/_/g, " ")}
            </span>
          )}
        </div>
        <span class="max-h-9 w-32 overflow-hidden text-[13px] leading-[18px] font-semibold">{entry.Name}</span>
        <span class="text-[12px] leading-4 text-muted">{entry.ReleaseDate!.slice(0, 4)}</span>
        <span class="flex h-[14px] gap-[5px] opacity-85">
          {platforms(entry.Platforms).slice(0, 6).map(({ file, name }) => (
            <img key={name} src={`Platforms/${file}`} class="size-[14px] object-contain" />
          ))}
        </span>
      </div>
      <span class="absolute top-[255px] left-[71px] size-[11px] rounded-full border-2 border-raised bg-primary" />
    </div>
  );
}

export const Chip = (props: { on: boolean; onClick: () => void; children: preact.ComponentChildren }) => (
  <button
    onClick={props.onClick}
    class={`h-[30px] rounded-small border px-[10px] text-[12.5px] font-semibold whitespace-nowrap transition-colors duration-150 ${
      props.on ? "border-primary-line bg-row-selected text-ink" : "border-line text-muted hover:border-line-strong hover:text-ink"
    }`}
  >
    {props.children}
  </button>
);
