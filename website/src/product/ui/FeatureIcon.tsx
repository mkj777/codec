import { useEffect, useRef, useState, type ReactNode } from 'react';
import type { IconName } from '../domain/product';

const drawings: Record<IconName, ReactNode> = {
  find: (
    <>
      <path className="i-case" d="M8 34h13v46H8zM24 26h17v54H24zM44 38h11v42H44zM58 22h15v58H58zM76 32h12v48H76z" />
      <g className="i-lens"><path className="i-handle" d="m44 62 12 12" /><circle className="i-sun" cx="33" cy="51" r="16" /><path className="i-glint" d="M24 50a9 9 0 0 1 8-8" /></g>
    </>
  ),
  launch: (
    <>
      <clipPath id="launch-sky"><path d="M0 0h96v82H0z" /></clipPath>
      <g clipPath="url(#launch-sky)"><g className="i-riser"><circle className="i-sun" cx="48" cy="44" r="29" /><path className="i-ink" d="M40 30v28l24-14z" /></g></g>
      <path className="i-case" d="M6 54h13v28H6zM22 62h9v20h-9zM65 62h9v20h-9zM77 54h13v28H77z" />
      <path className="i-line" d="M4 84h88" />
    </>
  ),
  page: (
    <>
      <path className="i-case" d="M14 10h68v76H14z" />
      <clipPath id="page-art"><path d="M14 10h68v38H14z" /></clipPath>
      <g clipPath="url(#page-art)"><path className="i-art" d="M14 10h68v38H14z" /><circle className="i-sun i-rise" cx="57" cy="34" r="13" /><path className="i-hill" d="M14 48V37l17-10 15 13 12-7 24 13v2z" /></g>
      <path className="i-line i-text" pathLength="1" d="M22 58h34" /><path className="i-line i-text" pathLength="1" d="M22 67h50" /><path className="i-line i-text" pathLength="1" d="M22 76h24" />
    </>
  ),
  steam: (
    <>
      <path className="i-frame" d="M13 13h22v22H13zM61 13h22v22H61zM13 61h22v22H13z" />
      {[[21, 21], [69, 21], [21, 69], [45, 11], [45, 27], [11, 45], [27, 45], [45, 45], [61, 45], [77, 45], [45, 61], [45, 77]].map(([x, y], i) => <rect key={i} className="i-bit" x={x} y={y} width="6" height="6" style={{ animationDelay: `${i * 45}ms` }} />)}
      <g className="i-pop"><circle className="i-sun" cx="72" cy="72" r="16" /><path className="i-tick" d="m65 72 5 5 9-10" /></g>
    </>
  ),
  favourite: (
    <>
      <path className="i-case" d="M10 36h14v46H10zM28 36h14v46H28zM68 36h16v46H68z" />
      <g className="i-pick"><path className="i-light" d="M46 36h18v46H46z" /><circle className="i-sun" cx="55" cy="49" r="6" /></g>
      <path className="i-line" d="M4 84h88" />
    </>
  ),
  update: (
    <>
      <g className="i-orbit"><path className="i-line" d="M48 10a38 38 0 1 1-34 21" /><path className="i-line" d="m11 18 3 13 13-3" /></g>
      <circle className="i-sun" cx="48" cy="48" r="20" /><path className="i-tick i-down" d="M48 38v19m-8-8 8 8 8-8" />
    </>
  ),
};

export const FeatureIcon = ({ name }: { name: IconName }) => {
  const icon = useRef<SVGSVGElement>(null);
  const [round, setRound] = useState(0);
  useEffect(() => {
    const seen = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return;
      setRound(1);
      seen.disconnect();
    }, { threshold: 0.6 });
    seen.observe(icon.current!);
    return () => seen.disconnect();
  }, []);
  return (
    <svg ref={icon} viewBox="0 0 96 96" aria-hidden="true" data-icon={name} data-played={round > 0} onPointerEnter={() => setRound((r) => r + 1)} className="size-28 overflow-visible">
      <g key={round} className={round ? 'i-play' : undefined}>{drawings[name]}</g>
    </svg>
  );
};
