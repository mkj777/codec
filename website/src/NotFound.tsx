import { button } from './shared/ui/button';
import { Mark } from './shared/ui/Mark';

export const NotFound = () => (
  <main className="flex min-h-svh flex-col items-start justify-center gap-6 px-5 md:px-[12vw]">
    <Mark className="size-20" />
    <h1 className="text-title font-bold">This page is not in the library</h1>
    <p className="text-haze">There is no page at this address.</p>
    <a className={button} href="/">Go to Sundown</a>
  </main>
);
