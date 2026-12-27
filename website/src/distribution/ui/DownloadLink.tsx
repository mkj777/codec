import { useEffect, useId, useState, type CSSProperties } from 'react';
import { currentRelease, installerUrl } from '../domain/release';

const fireflies = Array.from({ length: 11 }, (_, i) => ({
  left: `${5 + ((i * 61.8) % 90)}%`,
  top: `${((i * 29) % 24) - 8}%`,
  width: 3 + (i % 3),
  height: 3 + (i % 3),
  '--rise': `${3.2 + ((i * 7) % 5) * 0.9}rem`,
  '--sway': `${(((i * 5) % 7) - 3) * 0.4}rem`,
  '--time': `${2.2 + ((i * 3) % 5) * 0.35}s`,
  '--wait': `${((i * 37) % 11) * 0.13}s`,
}));
const large = 'bg-night-raised text-paper inset-ring inset-ring-[#ffc673]/30 gap-3.5 py-5 pr-8 pl-6 text-[1.25rem] [--icon:2rem] [--disc:#ffc673] [--arrow:var(--color-ink)]';
const small = 'bg-night/70 text-paper gap-2.5 py-3 pr-6 pl-4 text-[1.0625rem] [--icon:1.5rem] [--disc:var(--color-paper)] [--arrow:var(--color-night)]';

export const DownloadLink = ({ size = 'large' }: { size?: 'small' | 'large' }) => {
  const [started, setStarted] = useState(0);
  const disc = useId();
  useEffect(() => {
    if (!started) return;
    const id = setTimeout(() => setStarted(0), 5000);
    return () => clearTimeout(id);
  }, [started]);
  return (
    <span className="relative inline-flex">
      <a
        href={installerUrl(currentRelease)}
        aria-label="Download for Windows"
        data-started={started > 0 || undefined}
        onClick={() => setStarted((n) => n + 1)}
        className={`download group inline-flex items-center overflow-hidden rounded-full leading-none font-semibold active:scale-97 ${size === 'small' ? small : large}`}
      >
        <svg viewBox="0 0 32 32" className="size-(--icon)" aria-hidden="true">
          <clipPath id={disc}><circle cx="16" cy="13" r="11" /></clipPath>
          <circle cx="16" cy="13" r="11" className="disc" />
          <g clipPath={`url(#${disc})`}>
            <path key={started} d="M16 7.500v10m-4.500-4 4.500 4.500 4.500-4.500" fill="none" strokeWidth="2.600" strokeLinecap="round" strokeLinejoin="round" className="arrow" />
          </g>
          <path d="M3 29h26" stroke="currentColor" strokeWidth="3" strokeLinecap="round" />
        </svg>
        <span className="grid overflow-hidden py-1 text-left">
          <span className="col-start-1 row-start-1 transition-transform duration-500 ease-settle group-data-started:-translate-y-[200%]">Download for Windows</span>
          <span aria-hidden="true" className="col-start-1 row-start-1 translate-y-[200%] transition-transform duration-500 ease-settle group-data-started:translate-y-0">On its way</span>
        </span>
      </a>
      <span data-testid="fireflies" aria-hidden="true" className="fireflies pointer-events-none absolute inset-0">
        {fireflies.map((firefly, i) => <i key={i} style={firefly as CSSProperties} />)}
      </span>
      <span role="status" className="sr-only">{started ? 'Your download is starting' : ''}</span>
    </span>
  );
};
