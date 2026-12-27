import { useEffect, useState } from 'react';
import { currentRelease, installerUrl } from '../domain/release';

const cases = Array.from({ length: 34 }, (_, i) => ({ height: [13, 11, 13, 14, 11, 13][(i * i + i) % 6], lit: (i * 5) % 7 < 3 }));

const Shelf = () => (
  <svg viewBox="0 0 306 15" preserveAspectRatio="none" aria-hidden="true" className="absolute inset-x-0 bottom-0 -z-1 h-4 w-full translate-y-full transition-transform duration-500 ease-settle group-hover:translate-y-0 group-focus-visible:translate-y-0 group-data-started:translate-y-0">
    {cases.map((c, i) => (
      <g key={i}>
        <rect x={i * 9} y={15 - c.height} width="8" height={c.height} rx="1" className="fill-line" />
        {c.lit && <rect x={i * 9 + 2.5} y={18 - c.height} width="3" height="6" className="fill-paper opacity-0 transition-opacity duration-300 group-hover:opacity-100 group-focus-visible:opacity-100 group-data-started:opacity-100" style={{ transitionDelay: `${200 + ((i * 67) % 400)}ms` }} />}
      </g>
    ))}
  </svg>
);

const loud = 'bg-sun text-ink gap-3.5 py-5 pr-8 pl-6 text-[1.25rem] [--icon:2rem] [--disc:var(--color-ink)] [--arrow:var(--color-sun)]';
const calm = 'bg-night/70 text-paper gap-2.5 py-3 pr-6 pl-4 text-[1.0625rem] [--icon:1.5rem] [--disc:var(--color-paper)] [--arrow:var(--color-night)]';

export const DownloadLink = ({ greets = false, quiet = false }: { greets?: boolean; quiet?: boolean }) => {
  const [started, setStarted] = useState(0);
  const [hovered, setHovered] = useState(false);
  useEffect(() => {
    if (!started) return;
    const id = setTimeout(() => setStarted(0), 5000);
    return () => clearTimeout(id);
  }, [started]);
  return (
    <>
      <a
        href={installerUrl(currentRelease)}
        aria-label="Download for Windows"
        data-started={started > 0 || undefined}
        onPointerEnter={() => setHovered(true)}
        onClick={() => setStarted((n) => n + 1)}
        className={`group relative isolate inline-flex items-center overflow-hidden rounded-full leading-none font-semibold ${quiet ? calm : loud} transition-[color,scale] duration-300 hover:text-paper focus-visible:text-paper active:scale-97 data-started:text-paper`}
      >
        <span className="absolute inset-0 -z-2 bg-(image:--image-night) opacity-0 transition-opacity duration-500 group-hover:opacity-100 group-focus-visible:opacity-100 group-data-started:opacity-100" />
        <Shelf />
        <svg viewBox="0 0 32 32" className="size-(--icon)" aria-hidden="true">
          <svg width="32" height="27" viewBox="0 0 32 27">
            <g key={started} className={`${greets && !hovered && !started ? 'animate-sunset-late' : started ? 'animate-sunset' : ''} group-hover:animate-sunset`}>
              <circle cx="16" cy="13" r="11" className="fill-(--disc) transition-[fill] duration-300 group-hover:fill-sun group-focus-visible:fill-sun group-data-started:fill-sun" />
              <path d="M16 7.500v10m-4.500-4 4.500 4.500 4.500-4.500" fill="none" strokeWidth="2.600" strokeLinecap="round" strokeLinejoin="round" className="stroke-(--arrow) transition-[stroke] duration-300 group-hover:stroke-ink group-focus-visible:stroke-ink group-data-started:stroke-ink" />
            </g>
          </svg>
          <path d="M3 29h26" stroke="currentColor" strokeWidth="3" strokeLinecap="round" />
        </svg>
        <span className="grid overflow-hidden py-1">
          <span className="col-start-1 row-start-1 transition-transform duration-500 ease-settle group-data-started:-translate-y-[200%]">Download for Windows</span>
          <span aria-hidden="true" className="col-start-1 row-start-1 translate-y-[200%] transition-transform duration-500 ease-settle group-data-started:translate-y-0">On its way</span>
        </span>
      </a>
      <span role="status" className="sr-only">{started ? 'Your download is starting' : ''}</span>
    </>
  );
};
