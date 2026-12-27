import { currentRelease, firstSundown, isStillCodec } from '../domain/release';
import { DownloadLink } from './DownloadLink';

export const Download = () => (
  <section id="download" data-finale className="relative z-3 flex flex-col items-center bg-linear-to-b from-night to-transparent to-40% px-6 pt-28 pb-[38svh] text-center">
    <h2 className="mb-9 text-title font-bold">Call it a day. Play something.</h2>
    <DownloadLink />
    <p className="mt-6 max-w-[34rem]">
      Free and open source, for Windows 10 and 11, 64-bit. {currentRelease.size}, no account needed.
    </p>
    {isStillCodec(currentRelease) && (
      <p className="mt-4 max-w-[36rem] text-fine text-haze">
        Sundown was called Codec until now. Today you get version {currentRelease.version}, which still has the old name and look. Version {firstSundown}, the one on this page, follows as an automatic update.
      </p>
    )}
    <p className="mt-3 max-w-[36rem] text-fine text-haze">The installer is not signed yet. If Windows stops it, choose “More info”, then “Run anyway”.</p>
  </section>
);
