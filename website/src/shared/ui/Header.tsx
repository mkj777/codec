import { Dialog } from '@base-ui/react/dialog';
import { useEffect, useState } from 'react';
import { repository } from '../../distribution/domain/release';
import { Mark } from './Mark';

const links = [
  { name: 'Speed', href: '#speed' },
  { name: 'Features', href: '#features' },
  { name: 'Questions', href: '#questions' },
  { name: 'GitHub', href: repository },
];

export const Header = () => {
  const [open, setOpen] = useState(false);
  const [shown, setShown] = useState(false);
  const [away, setAway] = useState(false);
  const [offering, setOffering] = useState(false);
  useEffect(() => {
    let ending = false;
    const update = () => {
      setShown(scrollY > innerHeight * 0.6);
      setAway(scrollY > innerHeight * 0.95);
      setOffering(!ending);
    };
    const finale = new IntersectionObserver(([entry]) => {
      ending = entry.isIntersecting;
      update();
    }, { rootMargin: '0px 0px 80px' });
    finale.observe(document.querySelector('[data-finale] a')!);
    update();
    addEventListener('scroll', update, { passive: true });
    return () => {
      finale.disconnect();
      removeEventListener('scroll', update);
    };
  }, []);
  return (
    <header className={`fixed inset-x-0 top-0 z-10 transition-[translate,visibility,background-color] duration-400 ease-settle ${shown ? '' : 'invisible -translate-y-full'} ${away ? 'bg-night' : ''}`}>
      <div className="mx-auto flex max-w-[1560px] items-center px-5 py-3 md:px-10">
        <a href="/" className="group mr-auto flex items-center gap-3 text-[1.75rem] leading-none font-bold">
          <Mark className="size-9" />
          Sundown
        </a>
        <nav aria-label="Main" className="hidden gap-8 md:flex">
          {links.map((link) => (
            <a key={link.name} href={link.href} className="underline-offset-8 decoration-sun decoration-3 hover:underline">{link.name}</a>
          ))}
        </nav>
        <div className={`hidden overflow-clip transition-[max-width,opacity,visibility] duration-400 ease-settle md:block ${offering ? 'max-w-48 opacity-100' : 'invisible max-w-0 opacity-0'}`}>
          <a href="#download" className="ml-8 block rounded-full bg-paper px-5 py-3 leading-none font-semibold whitespace-nowrap text-night transition-colors hover:bg-sun">Download</a>
        </div>
        <Dialog.Root open={open} onOpenChange={setOpen}>
          <Dialog.Trigger className="-mr-2 grid size-12 cursor-pointer place-items-center md:hidden" aria-label="Menu">
            <svg viewBox="0 0 28 28" className="size-7" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" aria-hidden="true"><path d="M4 9h20M4 19h20" /></svg>
          </Dialog.Trigger>
          <Dialog.Portal>
            <Dialog.Popup className="fixed inset-0 z-20 flex flex-col bg-night px-5 py-5 text-paper transition-opacity duration-200 data-ending-style:opacity-0 data-starting-style:opacity-0">
              <div className="flex items-center justify-between">
                <Dialog.Title className="text-[1.75rem] leading-none font-bold">Sundown</Dialog.Title>
                <Dialog.Close className="-mr-2 grid size-12 cursor-pointer place-items-center" aria-label="Close menu">
                  <svg viewBox="0 0 28 28" className="size-7" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" aria-hidden="true"><path d="m6 6 16 16M22 6 6 22" /></svg>
                </Dialog.Close>
              </div>
              <nav aria-label="Menu" className="mt-auto flex flex-col gap-3 pb-10 text-title font-bold">
                {[...links, { name: 'Download', href: '#download' }].map((link) => (
                  <a key={link.name} href={link.href} onClick={() => setOpen(false)}>{link.name}</a>
                ))}
              </nav>
            </Dialog.Popup>
          </Dialog.Portal>
        </Dialog.Root>
      </div>
    </header>
  );
};
