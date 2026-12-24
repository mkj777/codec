import { X } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useState } from "react";
import { ask, tell } from "./native";
import { Button, IconButton, MenuItem, Reveal } from "./parts";
import { type Detail, hide, patch, set } from "./store";
import { size } from "./text";

/** What starts when the player presses Play, in words. */
function launchTarget(game: Detail) {
  const [script, program] = [String(game.LaunchScript ?? ""), String(game.Executable ?? "")];
  if (script && (game.UseLaunchScriptOverride || !program)) return script;
  if (game.UseExecutableOverride && program) return program;
  const source = String(game.ImportedFrom ?? "");
  if (/^steam/i.test(source)) return "Launches through Steam";
  if (/^epic/i.test(source)) return "Launches through Epic Games";
  if (/^riot/i.test(source)) return "Launches through Riot Games";
  return program || "No launch target selected";
}

export function GameSettings({ game }: { game: Detail }) {
  const [changing, setChanging] = useState(false);
  const [sure, setSure] = useState(false);
  const changed = !!game.UseLaunchScriptOverride || !!game.UseExecutableOverride;
  const source = String(game.ImportedFrom ?? "");
  const pick = (what: string) => {
    setChanging(false);
    tell("pick", { what, game: game.Id });
  };
  return (
    <aside class="flex h-full w-[340px] flex-col gap-5 border-l border-line bg-raised px-5 pt-11 pb-5 shadow-[-18px_0_44px_#00000066]">
      <header class="flex items-center justify-between">
        <h2 class="text-[18px] leading-6 font-bold">Game Settings</h2>
        <IconButton icon={X} label="Close game settings" onClick={() => set({ overlay: null })} />
      </header>
      {!!game.IsSteamOwned && !/^steam/i.test(source) && <p class="text-muted">You also own this on Steam</p>}
      <Group label="FOLDER SIZE">
        <div class="flex items-baseline gap-2">
          <span class="text-[15px] font-semibold">{Number(game.FolderSize) ? size(Number(game.FolderSize)) : "Unknown"}</span>
          {source && <span class="text-[12px] text-muted">via {source}</span>}
        </div>
      </Group>
      <Group label="LAUNCH OPTIONS">
        <p class="leading-5 break-all text-ink-soft">{launchTarget(game)}</p>
        <div class="relative flex gap-2">
          <Button onClick={() => setChanging(!changing)}>Change</Button>
          {changed && (
            <Button kind="text" onClick={() => patch(game.Id, { LaunchScript: null, UseLaunchScriptOverride: false, UseExecutableOverride: false })}>
              Reset
            </Button>
          )}
          <Reveal open={changing} rise class="absolute top-9 left-0 w-[180px] rounded-medium border border-line bg-raised p-[6px] shadow-[0_18px_44px_#00000080]">
            <MenuItem onClick={() => pick("script")}>Launch script</MenuItem>
            <MenuItem onClick={() => pick("executable")}>Executable</MenuItem>
          </Reveal>
        </div>
      </Group>
      <Group label="LIBRARY">
        {sure ? (
          <div class="flex flex-col gap-2">
            <span class="font-semibold">Are you sure?</span>
            <p class="text-[12px] leading-4 text-muted">Hidden from your library and ignored by scans. Undo it in Options.</p>
            <div class="flex gap-2">
              <Button kind="primary" onClick={() => hide(game.Id)}>Yes</Button>
              <Button kind="text" onClick={() => setSure(false)}>No</Button>
            </div>
          </div>
        ) : (
          <div class="flex gap-2">
            {!!game.FolderLocation && <Button onClick={() => ask("folder", game.Id)}>Open Folder</Button>}
            <Button onClick={() => setSure(true)}>Hide and ignore</Button>
          </div>
        )}
      </Group>
    </aside>
  );
}

const Group = (props: { label: string; children: ComponentChildren }) => (
  <section class="flex flex-col gap-2">
    <h3 class="text-[11.5px] leading-4 font-semibold tracking-[0.6px] text-muted">{props.label}</h3>
    {props.children}
  </section>
);
