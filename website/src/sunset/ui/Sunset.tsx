import { useEffect, useRef } from 'react';
import { DownloadLink } from '../../distribution/ui/DownloadLink';
import { sunsetAt, WORD } from '../domain/sunset';
import type { ShelfScene } from '../infrastructure/shelf-scene';

const whenIdle = (run: () => void) => {
  if ('requestIdleCallback' in window) {
    const id = requestIdleCallback(run, { timeout: 1200 });
    return () => cancelIdleCallback(id);
  }
  const id = setTimeout(run, 200);
  return () => clearTimeout(id);
};

export const Sunset = () => {
  const hero = useRef<HTMLElement>(null);
  const canvas = useRef<HTMLCanvasElement>(null);
  const sky = useRef<HTMLDivElement>(null);
  const word = useRef<HTMLSpanElement>(null);
  const claim = useRef<HTMLSpanElement>(null);
  const pitch = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const surface = canvas.current!;
    const letters = [...word.current!.children] as HTMLElement[];
    const finale = document.querySelector('[data-finale]');
    let scene: ShelfScene | undefined;
    let gone = false;

    const follow = () => {
      const length = hero.current!.offsetHeight - innerHeight;
      const { drop, night } = sunsetAt(scrollY / length);
      letters.forEach((letter, i) => (letter.style.translate = `0 ${drop[i] * 62}svh`));
      sky.current!.style.setProperty('--night', String(night));
      word.current!.style.visibility = night === 1 && drop.every((d) => d === 1) ? 'hidden' : '';
      const fade = Math.max(0, 1 - scrollY / 150);
      for (const text of [claim.current!, pitch.current!]) {
        text.style.opacity = String(fade);
        text.style.visibility = fade ? '' : 'hidden';
      }
      const nearing = finale && finale.getBoundingClientRect().top < innerHeight;
      const left = document.documentElement.scrollHeight - innerHeight - scrollY;
      scene?.aim({ night, finale: nearing ? 1 - 2 * Math.min(1, Math.max(0, left / (innerHeight * 0.5))) : 0 });
    };
    const resize = () => {
      const sun = letters[WORD.indexOf('o')];
      scene?.resize((sun.offsetLeft + sun.offsetWidth / 2) / innerWidth);
      follow();
    };
    const point = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse') return;
      const covered = scrollY > innerHeight * 1.6 && (!finale || finale.getBoundingClientRect().top > innerHeight);
      if (!covered) scene?.point((e.clientX / innerWidth) * 2 - 1, 1 - (e.clientY / innerHeight) * 2);
    };
    const leave = () => scene?.leave();

    const start = async () => {
      const { createShelfScene } = await import('../infrastructure/shelf-scene');
      if (gone) return;
      const probe = document.createElement('canvas').getContext('webgl2');
      if (!probe) {
        surface.dataset.shelf = 'unavailable';
        return;
      }
      probe.getExtension('WEBGL_lose_context')?.loseContext();
      const created = await createShelfScene(surface, matchMedia('(prefers-reduced-motion: reduce)').matches);
      if (gone) return created.dispose();
      scene = created;
      resize();
      surface.style.opacity = '1';
    };

    const cancel = whenIdle(start);
    follow();
    addEventListener('scroll', follow, { passive: true });
    addEventListener('resize', resize);
    addEventListener('pointermove', point, { passive: true });
    document.documentElement.addEventListener('pointerleave', leave);
    return () => {
      gone = true;
      cancel();
      removeEventListener('scroll', follow);
      removeEventListener('resize', resize);
      removeEventListener('pointermove', point);
      document.documentElement.removeEventListener('pointerleave', leave);
      scene?.dispose();
    };
  }, []);

  return (
    <>
      <div ref={sky} aria-hidden="true" className="sky fixed inset-0 z-0" />
      <canvas ref={canvas} data-shelf="waiting" aria-hidden="true" className="pointer-events-none fixed inset-0 z-2 h-full w-full opacity-0 transition-opacity duration-500" />
      <section ref={hero} className="h-[190svh]">
        <h1>
          <span className="sr-only">Sundown: </span>
          <span ref={word} aria-hidden="true" className="fixed inset-x-0 bottom-[25svh] z-1 flex justify-center text-word font-extrabold tracking-[-0.035em] select-none md:bottom-[25svh]">
            {WORD.map((letter, i) =>
              letter === 'o' ? (
                <span key={i} className="relative text-transparent">
                  o
                  <span data-testid="sun" className="absolute top-[0.217em] left-[0.005em] size-[0.56em] animate-sunfall rounded-full bg-sun shadow-[0_0_0.22em_0.03em_#ffb27a]" />
                </span>
              ) : (
                <span key={i}>{letter}</span>
              ),
            )}
          </span>
          <span ref={claim} className="absolute top-28 left-5 z-3 max-w-[11em] text-claim font-bold md:top-[17svh] md:left-10">One shelf for every game on your PC</span>
        </h1>
        <div ref={pitch} className="absolute top-50 right-5 left-5 z-3 flex flex-col items-start gap-6 md:top-[17svh] md:right-10 md:left-auto md:w-[26rem]">
          <p>Sundown is a free game library for Windows. It finds your games wherever they are installed, and starts them from one place.</p>
          <DownloadLink />
        </div>
      </section>
    </>
  );
};
