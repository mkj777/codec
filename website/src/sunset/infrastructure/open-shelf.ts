import type { ShelfScene, ShelfState, Surface } from './shelf-scene';
import type { Answer, Command } from './shelf-worker';

const inWorker = (canvas: HTMLCanvasElement, surface: Surface, report: (state: ShelfState) => void) =>
  new Promise<ShelfScene | undefined | 'incapable'>((resolve) => {
    const worker = new Worker(new URL('./shelf-worker.ts', import.meta.url), { type: 'module' });
    const send = (command: Command, transfer: Transferable[] = []) => worker.postMessage(command, transfer);
    const giveUp = () => {
      worker.terminate();
      resolve('incapable');
    };
    worker.onerror = giveUp;
    worker.onmessage = ({ data }: MessageEvent<Answer>) => {
      if ('state' in data) report(data.state);
      else if ('ready' in data) {
        if (!data.ready) return resolve(undefined);
        resolve({
          aim: (target) => send({ call: 'aim', with: [target] }),
          point: (x, y) => send({ call: 'point', with: [x, y] }),
          leave: () => send({ call: 'leave', with: [] }),
          resize: (screen) => send({ call: 'resize', with: [screen] }),
          dispose: () => worker.terminate(),
        });
      } else if (data.capable) {
        const offscreen = canvas.transferControlToOffscreen();
        send({ start: { canvas: offscreen, surface } }, [offscreen]);
      } else giveUp();
    };
  });

export const openShelf = async (canvas: HTMLCanvasElement, report: (state: ShelfState) => void) => {
  const surface: Surface = {
    width: canvas.clientWidth,
    height: canvas.clientHeight,
    density: devicePixelRatio,
    phone: matchMedia('(pointer: coarse)').matches,
    calm: matchMedia('(prefers-reduced-motion: reduce)').matches,
  };
  if ('OffscreenCanvas' in window && 'transferControlToOffscreen' in canvas) {
    const scene = await inWorker(canvas, surface, report);
    if (scene !== 'incapable') return scene;
  }
  const { createShelfScene } = await import('./shelf-scene');
  return createShelfScene(canvas, surface, report);
};
