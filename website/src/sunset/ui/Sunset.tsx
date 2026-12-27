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
    let view = { width: 0, height: 0, hero: 0, page: 0, finale: Infinity };

    const measure = () => {
      view = {
        width: sky.current!.clientWidth,
        height: sky.current!.clientHeight,
        hero: hero.current!.offsetHeight,
        page: document.documentElement.scrollHeight,
        finale: finale ? finale.getBoundingClientRect().top + scrollY : Infinity,
      };
    };

    const follow = () => {
      const top = scrollY;
      const { drop, night } = sunsetAt(top / (view.hero - view.height));
      letters.forEach((letter, i) => (letter.style.transform = `translate3d(0, ${Math.round(drop[i] * view.height * 0.62)}px, 0)`));
      const [dusk, dark] = sky.current!.children as unknown as HTMLElement[];
      dusk.style.opacity = String(Math.min(1, night * 2));
      dark.style.opacity = String(Math.max(0, night * 2 - 1));
      word.current!.style.visibility = night === 1 && drop.every((d) => d === 1) ? 'hidden' : '';
      const fade = Math.max(0, 1 - top / 150);
      for (const text of [claim.current!, pitch.current!]) {
        text.style.opacity = String(fade);
        text.style.visibility = fade ? '' : 'hidden';
      }
      const nearing = view.finale < top + view.height;
      const left = view.page - view.height - top;
      scene?.aim({ night, finale: nearing ? 1 - 2 * Math.min(1, Math.max(0, left / (view.height * 0.5))) : 0 });
    };
    const fit = () => {
      const sun = letters[WORD.indexOf('o')];
      scene?.resize({ width: view.width, height: view.height, top: surface.offsetTop, sun: (sun.offsetLeft + sun.offsetWidth / 2) / view.width });
      follow();
    };
    const resize = () => {
      const { width, height } = view;
      measure();
      if (view.width !== width || view.height !== height) fit();
    };
    const point = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse') return;
      const covered = scrollY > view.height * 1.6 && view.finale > scrollY + view.height;
      if (!covered) scene?.point((e.clientX / innerWidth) * 2 - 1, 1 - (e.clientY / innerHeight) * 2);
    };
    const leave = () => scene?.leave();

    const start = async () => {
      const { createShelfScene } = await import('../infrastructure/shelf-scene');
      if (gone) return;
      const created = await createShelfScene(surface, matchMedia('(prefers-reduced-motion: reduce)').matches);
      if (!created) {
        surface.dataset.shelf = 'unavailable';
        return;
      }
      if (gone) return created.dispose();
      scene = created;
      fit();
      surface.style.opacity = '1';
    };

    const cancel = whenIdle(start);
    measure();
    follow();
    const contents = new ResizeObserver(measure);
    contents.observe(document.body);
    addEventListener('scroll', follow, { passive: true });
    addEventListener('resize', resize);
    addEventListener('pointermove', point, { passive: true });
    document.documentElement.addEventListener('pointerleave', leave);
    return () => {
      gone = true;
      cancel();
      contents.disconnect();
      removeEventListener('scroll', follow);
      removeEventListener('resize', resize);
      removeEventListener('pointermove', point);
      document.documentElement.removeEventListener('pointerleave', leave);
      scene?.dispose();
    };
  }, []);

  return (
    <>
      <div ref={sky} aria-hidden="true" className="fixed inset-x-0 top-0 z-0 h-lvh bg-(image:--image-dusk)">
        <div className="absolute inset-0 bg-(image:--image-afterglow) opacity-0 will-change-[opacity]" />
        <div className="absolute inset-0 bg-(image:--image-night) opacity-0 will-change-[opacity]" />
      </div>
      <canvas ref={canvas} data-shelf="waiting" aria-hidden="true" className="pointer-events-none fixed inset-x-0 top-0 z-2 h-lvh w-full opacity-0 portrait:top-[50lvh] portrait:h-[50lvh] transition-opacity duration-500" />
      <section ref={hero} className="h-[190svh]">
        <h1>
          <span className="sr-only">Sundown: </span>
          <span ref={word} aria-hidden="true" className="fixed inset-x-0 top-0 z-1 flex h-lvh items-end justify-center pb-[25lvh] text-word font-extrabold tracking-[-0.035em] select-none">
            {WORD.map((letter, i) =>
              letter === 'o' ? (
                <span key={i} className="relative text-transparent will-change-transform">
                  o
                  <span data-testid="sun" className="absolute top-[0.217em] left-[0.005em] size-[0.56em] animate-sunfall rounded-full will-change-transform bg-sun shadow-[0_0_0.22em_0.03em_#ffb27a]" />
                </span>
              ) : (
                <span key={i} className="will-change-transform">{letter}</span>
              ),
            )}
          </span>
          <span ref={claim} className="absolute top-28 left-5 z-3 max-w-[11em] text-claim font-bold md:top-[17svh] md:left-10">One shelf for every game on your PC</span>
        </h1>
        <div ref={pitch} className="absolute top-50 right-5 left-5 z-3 flex flex-col items-start gap-6 md:top-[17svh] md:right-10 md:left-auto md:w-[26rem]">
          <p>Sundown is a free game library for Windows. It finds your games wherever they are installed, and starts them from one place.</p>
          <DownloadLink greets />
        </div>
      </section>
    </>
  );
};
