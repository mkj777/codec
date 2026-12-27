import { useEffect, useRef } from 'react';
import { DownloadLink } from '../../distribution/ui/DownloadLink';
import { sunsetAt, WORD } from '../domain/sunset';

const picture = 'absolute inset-0 size-full object-cover object-bottom portrait:object-[13%_100%]';

export const Sunset = () => {
  const hero = useRef<HTMLElement>(null);
  const dusk = useRef<HTMLImageElement>(null);
  const night = useRef<HTMLImageElement>(null);
  const valley = useRef<HTMLDivElement>(null);
  const word = useRef<HTMLSpanElement>(null);
  const claim = useRef<HTMLSpanElement>(null);
  const pitch = useRef<HTMLParagraphElement>(null);
  const action = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const letters = [...word.current!.children] as HTMLElement[];
    let height = 0;
    let way = 1;
    let end = Infinity;
    const footer = document.querySelector('footer')!;
    const follow = () => {
      const now = sunsetAt(scrollY / way);
      letters.forEach((letter, i) => (letter.style.transform = `translate3d(0, ${Math.round(now.drop[i] * height * 0.62)}px, 0)`));
      dusk.current!.style.opacity = String(1 - now.night);
      night.current!.style.opacity = String(now.night);
      valley.current!.style.transform = `translate3d(0, ${Math.min(0, end - scrollY - height)}px, 0)`;
      word.current!.style.visibility = now.night === 1 && now.drop.every((d) => d === 1) ? 'hidden' : '';
      const fade = Math.max(0, 1 - scrollY / 150);
      for (const text of [claim.current!, pitch.current!, action.current!]) {
        text.style.opacity = String(fade);
        text.style.visibility = fade ? '' : 'hidden';
      }
    };
    const measure = () => {
      height = word.current!.offsetHeight;
      way = hero.current!.offsetHeight - height;
      end = footer.getBoundingClientRect().top + scrollY;
      follow();
    };
    measure();
    const page = new ResizeObserver(measure);
    page.observe(document.body);
    addEventListener('scroll', follow, { passive: true });
    addEventListener('resize', measure);
    return () => {
      page.disconnect();
      removeEventListener('scroll', follow);
      removeEventListener('resize', measure);
    };
  }, []);

  return (
    <>
      <div aria-hidden="true" className="fixed inset-x-0 top-0 z-0 h-lvh bg-(image:--image-night)">
        <img ref={dusk} src="/hero/valley.webp" alt="" fetchPriority="high" className={`${picture} will-change-[opacity]`} />
      </div>
      <div ref={valley} data-testid="valley" aria-hidden="true" className="will-change-transform pointer-events-none fixed inset-x-0 top-0 z-2 h-lvh">
        <img src="/hero/valley-front.webp" alt="" fetchPriority="high" className={picture} />
        <img ref={night} data-testid="valley-night" src="/hero/valley-front-night.webp" alt="" fetchPriority="low" className={`${picture} opacity-0 will-change-[opacity]`} />
      </div>
      <section ref={hero} className="h-[190svh]">
        <div data-testid="sky-text" className="absolute inset-x-5 top-0 flex h-(--sky) flex-col items-center justify-center pb-[calc(var(--sky)*0.08)] text-center md:inset-x-0">
          <h1>
            <span className="sr-only">Sundown: </span>
            <span ref={word} data-testid="word" aria-hidden="true" className="fixed inset-x-0 top-0 z-1 flex h-lvh items-end justify-center pb-[17lvh] text-word font-extrabold tracking-[-0.035em] select-none portrait:pb-[27lvh]">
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
            <span ref={claim} data-claim className="relative z-3 block text-claim font-bold">One library to rule them all</span>
          </h1>
          <p ref={pitch} className="relative z-3 mt-4 max-w-[36rem] md:mt-5">Sundown is a free game library for Windows. It finds your games wherever they are installed, and starts them from one place.</p>
          <div ref={action} className="relative z-3 mt-6 md:absolute md:top-[calc(100svh-7rem)] md:right-10 md:mt-0">
            <DownloadLink size="small" />
          </div>
        </div>
      </section>
    </>
  );
};
