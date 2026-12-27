import { repository } from '../../distribution/domain/release';

const links = [
  { name: 'Releases', href: `${repository}/releases` },
  { name: 'Source code', href: repository },
  { name: 'Report a problem', href: `${repository}/issues` },
  { name: 'Imprint', href: 'https://www.maximiliankielholz.de/impressum' },
  { name: 'Privacy', href: 'https://www.maximiliankielholz.de/datenschutz' },
];

export const Footer = () => (
  <footer className="relative z-3 bg-night px-5 pt-5 pb-10 text-fine text-haze md:px-10">
    <div className="pointer-events-none absolute inset-x-0 bottom-full h-28 bg-linear-to-t from-night via-night/55 via-40% to-transparent" />
    <div className="mx-auto flex max-w-[1480px] flex-wrap justify-between gap-x-10 gap-y-5">
      <p>
        Made by <a className="text-paper underline underline-offset-4" href="https://www.maximiliankielholz.de/">Maximilian Kielholz</a>, with <a className="text-paper underline underline-offset-4" href="https://github.com/LeMIT2427">Leon Terme</a>
      </p>
      <nav aria-label="Footer" className="flex flex-wrap gap-x-7 gap-y-2">
        {links.map((link) => <a key={link.name} href={link.href} className="underline-offset-4 hover:text-paper hover:underline">{link.name}</a>)}
      </nav>
    </div>
  </footer>
);
