import { Library, Wrench, X } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useState } from "react";
import { tell } from "./native";
import { IconButton, MenuItem, Reveal } from "./parts";
import { type Detail, hide, patch, set, uninstall } from "./store";
import { size } from "./text";

/** What starts when the player presses Play, in words. */
function launchTarget(game: Detail) {
  const [script, program] = [String(game.LaunchScript ?? ""), String(game.Executable ?? "")];
  if (script && (game.UseLaunchScriptOverride || !program)) return script;
  if (game.UseExecutableOverride && program) return program;
  const source = String(game.ImportedFrom ?? "");
  if (/^steam/i.test(source)) return "Launches through Steam";
  if (/^epic/i.test(source)) return "Launches through Epic Games";
  if (/^battle\.net/i.test(source)) return "Launches through Battle.net";
  if (/^riot/i.test(source)) return "Launches through Riot Games";
  return program || "No launch target selected";
}

export function GameSettings({ game }: { game: Detail }) {
  const [changing, setChanging] = useState(false);
  const [sure, setSure] = useState(false);
  const changed = !!game.UseLaunchScriptOverride || !!game.UseExecutableOverride;
  const source = String(game.ImportedFrom ?? "");
  const reset = () => {
    // Riot's imported shortcut comes back; see where a choice keeps it.
    const own = /^riot/i.test(source) && !game.UseLaunchScriptOverride ? game.LaunchScript : null;
    patch(game.Id, { LaunchScript: game.ImportedLaunchScript ?? own ?? null, UseLaunchScriptOverride: false, UseExecutableOverride: false });
  };
  const pick = (what: string) => {
    setChanging(false);
    tell("pick", { what, game: game.Id });
  };
  return (
    <aside class="h-full overflow-y-auto rounded-l-large border border-r-0 border-line bg-canvas">
      <div class="relative flex min-h-full flex-col gap-3 p-4">
        {changing && <div class="absolute inset-0" onClick={() => setChanging(false)} />}
        <header class="flex items-center gap-2">
          <Wrench size={14} strokeWidth={1.75} class="text-muted" />
          <h2 class="flex-1 text-[16px] leading-6 font-bold">Game Settings</h2>
          <IconButton icon={X} size={15} label="Close game settings" onClick={() => set({ overlay: null })} />
        </header>
        <div class="rounded-medium border border-line bg-surface px-3 py-1">
          {!!game.IsSteamOwned && !/^steam/i.test(source) && (
            <p class="mt-2 flex w-fit items-center gap-2 rounded-small border border-primary-line bg-primary-wash px-2 py-1 text-[11.5px] leading-4 font-semibold">
              <Library size={12} strokeWidth={1.75} class="text-primary-text" />
              You also own this on Steam
            </p>
          )}
          <div class="flex items-center py-2">
            <div class="flex-1">
              <Label>FOLDER SIZE</Label>
              <Value>{Number(game.FolderSize) ? size(Number(game.FolderSize)) : "Unknown"}</Value>
            </div>
            {source && (
              <div class="flex items-center gap-1 border-l border-line py-2 pl-3">
                <span class="text-[12px] leading-4 text-muted">via</span>
                <Value>{source}</Value>
              </div>
            )}
          </div>
          <div class="border-t border-line py-2">
            <Label>LAUNCH OPTIONS</Label>
            <p data-own class="text-[12px] leading-[17px] font-semibold break-all">{launchTarget(game)}</p>
            <div class="relative mt-2 flex gap-2">
              <Act onClick={() => setChanging(!changing)}>Change</Act>
              {changed && <Act onClick={reset}>Reset</Act>}
              <Reveal open={changing} rise class="popup menu absolute top-9 left-0 z-1 w-[180px] rounded-medium p-[6px]">
                <MenuItem onClick={() => pick("script")}>Launch script</MenuItem>
                <MenuItem onClick={() => pick("executable")}>Executable</MenuItem>
              </Reveal>
            </div>
          </div>
        </div>
        <div class="relative mt-auto">
          <Label>LIBRARY</Label>
          <div class="mt-2 grid grid-cols-2 gap-2">
            <Act wide disabled={!game.FolderLocation} onClick={() => tell("folder", game.Id)}>Open Folder</Act>
            {game.Uninstalls && <Act wide onClick={() => uninstall(game.Id)}>Uninstall</Act>}
            <Act wide strong across={!!game.Uninstalls} onClick={() => setSure(true)}>Hide and ignore</Act>
          </div>
          <Reveal open={sure} rise class="popup menu absolute right-0 bottom-0 left-0 z-1 rounded-medium p-3">
            <Value>Are you sure?</Value>
            <p class="mt-[2px] text-[12px] leading-4 text-muted">Hidden from your library and ignored by scans. Undo it in Options.</p>
            <div class="mt-3 grid grid-cols-2 gap-2">
              <Act wide onClick={() => setSure(false)}>No</Act>
              <Act wide strong onClick={() => hide(game.Id)}>Yes</Act>
            </div>
          </Reveal>
        </div>
      </div>
    </aside>
  );
}

const Label = (props: { children: string }) => <h3 class="text-[11px] leading-[15px] font-semibold tracking-[0.44px] text-primary-text">{props.children}</h3>;
const Value = (props: { children: ComponentChildren }) => <span class="block text-[13px] leading-[18px] font-semibold">{props.children}</span>;

const Act = (props: { wide?: boolean; strong?: boolean; across?: boolean; disabled?: boolean; onClick: () => void; children: string }) => (
  <button
    disabled={props.disabled}
    onClick={props.onClick}
    class={`flex items-center justify-center rounded-small border font-semibold transition-colors duration-150 disabled:opacity-40 ${props.wide ? "h-9 text-[13px]" : "h-[30px] px-3 text-[12px]"} ${props.across ? "col-span-2" : ""} ${
      props.strong
        ? "border-primary-line bg-primary-wash text-primary-text hover:border-primary hover:text-ink"
        : "border-line bg-surface text-ink-soft hover:border-line-strong hover:bg-wash hover:text-ink"
    }`}
  >
    {props.children}
  </button>
);
