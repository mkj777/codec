import { createShelfScene, type ShelfScene, type ShelfState, type Surface } from './shelf-scene';

export type Command = { start: { canvas: OffscreenCanvas; surface: Surface } } | { [K in keyof ShelfScene]: { call: K; with: Parameters<ShelfScene[K]> } }[keyof ShelfScene];
export type Answer = { capable: boolean } | { state: ShelfState } | { ready: boolean };

const answer = (message: Answer) => postMessage(message);
let scene: ShelfScene | undefined;

addEventListener('message', async ({ data }: MessageEvent<Command>) => {
  if ('start' in data) {
    scene = await createShelfScene(data.start.canvas, data.start.surface, (state) => answer({ state }));
    answer({ ready: Boolean(scene) });
  } else (scene?.[data.call] as ((...args: unknown[]) => void) | undefined)?.(...data.with);
});

const trial = 'OffscreenCanvas' in self ? new OffscreenCanvas(1, 1).getContext('webgl2') : null;
trial?.getExtension('WEBGL_lose_context')?.loseContext();
answer({ capable: Boolean(trial) && 'requestAnimationFrame' in self });
