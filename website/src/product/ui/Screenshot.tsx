const widths = [640, 960, 1280];

export const Screenshot = ({ name, alt, sizes }: { name: string; alt: string; sizes: string }) => (
  <img
    src={`/screens/${name}-1280.webp`}
    srcSet={widths.map((w) => `/screens/${name}-${w}.webp ${w}w`).join(', ')}
    sizes={sizes}
    width="1280"
    height="760"
    loading="lazy"
    alt={alt}
    className="h-auto w-full rounded-window ring-1 ring-line"
  />
);
