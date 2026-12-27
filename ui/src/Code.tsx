import { useApp } from "./store";

/** The sign-in code for the Steam mobile app; a quiet square until Steam has sent one. */
export function SteamCode({ side }: { side: number }) {
  const rows = useApp((s) => s.steam.code);
  const path = rows?.map((row, y) => [...row.matchAll(/1+/g)].map((run) => `M${run.index} ${y}h${run[0].length}v1h-${run[0].length}z`).join("")).join("");
  return (
    <div class={`flex-none rounded-medium ${rows ? "bg-white p-2" : "bg-wash"}`} style={{ width: side, height: side }}>
      {rows && (
        <svg class="h-full w-full" viewBox={`0 0 ${rows[0].length} ${rows.length}`}>
          <path d={path} fill="#000000" />
        </svg>
      )}
    </div>
  );
}
