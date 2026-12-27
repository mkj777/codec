import type { ReactNode } from 'react';
import { firstSundown, repository } from '../../distribution/domain/release';
import { SearchReplay } from '../../replay/ui/SearchReplay';
import { features, measurements, sources } from '../domain/product';
import { FeatureIcon } from './FeatureIcon';
import { Questions } from './Questions';
import { Screenshot } from './Screenshot';

const Lead = ({ title, children }: { title: string; children: ReactNode }) => (
  <div className="mb-14 grid items-end gap-x-16 gap-y-5 lg:grid-cols-[1.3fr_1fr]">
    <h2 className="text-title font-bold">{title}</h2>
    <p className="max-w-[56ch] text-haze">{children}</p>
  </div>
);

export const Product = () => (
  <div className="relative z-3 bg-night">
    <div className="mx-auto max-w-[1320px] space-y-32 px-5 py-28 md:space-y-48 md:px-10 md:py-40">
      <section>
        <Lead title="All your launchers, one quiet window">
          Your games are spread over Steam, Epic, Riot and a few folders you forgot about. Sundown puts them next to each other: what you played last on the left, what you never started in front of you.
        </Lead>
        <Screenshot name="library" alt="The Sundown library: recently played games in a list on the left, large covers of games not played yet on the right, installed games below." sizes="(max-width: 1320px) 94vw, 1240px" />
      </section>

      <section id="speed">
        <Lead title="Forty games in 1.2 seconds">That is how long a first search takes, with names and covers. Run it here at its real speed, next to the version from July.</Lead>
        <SearchReplay />
        <p className="mt-8 max-w-[72ch] text-fine text-haze">
          Replayed from times measured on one PC in December 2026, with 40 games to find. 0.8.0 found up to 37 of them. If nobody has looked up your games before, a first search takes up to 2.4 seconds.
        </p>
      </section>

      <section id="features">
        <h2 className="mb-16 text-title font-bold">What it does</h2>
        <ul className="grid gap-x-16 gap-y-16 md:grid-cols-2">
          {features.map((feature) => (
            <li key={feature.icon} className="grid grid-cols-[7rem_1fr] items-center gap-7 max-sm:grid-cols-1 max-sm:gap-4">
              <FeatureIcon name={feature.icon} />
              <div>
                <h3 className="mb-2 text-name font-bold">{feature.name}</h3>
                <p className="max-w-[44ch] text-haze">{feature.text}</p>
              </div>
            </li>
          ))}
        </ul>
      </section>

      <section className="grid items-center gap-x-14 gap-y-10 lg:grid-cols-[1.7fr_1fr]">
        <Screenshot name="game-page" alt="The page of the game Hades in Sundown: artwork across the top with a Play button, below it achievements, reviews, playing time and price." sizes="(max-width: 1024px) 94vw, 780px" />
        <div>
          <h2 className="mb-6 text-title font-bold lg:text-[3rem]">Know what you are in for</h2>
          <p className="mb-4 text-haze">Is it any good, how long does it take, does it work with a controller? The page of a game answers that before you install 100 GB.</p>
          <p className="text-haze">The facts come from Steam, IGDB, HowLongToBeat and other game databases. You do not have to enter a thing.</p>
        </div>
      </section>

      <section>
        <Lead title="Asleep while you play">A game library has one job, and it is over once the game starts. After that, Sundown does as little as it can.</Lead>
        <dl className="grid gap-x-12 gap-y-10 sm:grid-cols-2 lg:grid-cols-4">
          {measurements.map((m) => (
            <div key={m.name} className="flex flex-col-reverse justify-end border-t-4 border-line pt-5">
              <dt className="mt-2 max-w-[18ch] text-haze">{m.name}</dt>
              <dd className="text-[3.25rem] leading-none font-bold whitespace-nowrap">{m.value}</dd>
            </div>
          ))}
        </dl>
        <p className="mt-10 text-fine text-haze">
          Measured with version {firstSundown} on 24 and 25 December 2026. <a className="text-paper underline underline-offset-4" href={`${repository}#fast-when-you-ask`}>All measurements</a>
        </p>
      </section>

      <section className="grid gap-10 lg:grid-cols-[1fr_1.6fr]">
        <h2 className="text-title font-bold lg:text-[3rem]">Where it finds your games</h2>
        <table className="w-full border-t-2 border-line text-left">
          <thead className="sr-only"><tr><th scope="col">Source</th><th scope="col">How its games get into the library</th></tr></thead>
          <tbody>
            {sources.map((source) => (
              <tr key={source.name} className="border-b-2 border-line align-baseline max-sm:block max-sm:py-4">
                <th scope="row" className="py-5 pr-8 text-name font-semibold max-sm:block max-sm:p-0">{source.name}</th>
                <td className="py-5 text-haze max-sm:block max-sm:p-0">{source.how}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>

      <Questions />
    </div>
  </div>
);
