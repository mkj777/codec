import { button } from '../../shared/ui/button';
import { currentRelease, installerUrl } from '../domain/release';

export const DownloadLink = () => (
  <a className={button} href={installerUrl(currentRelease)}>
    <svg viewBox="0 0 28 28" className="size-7" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" aria-hidden="true">
      <circle cx="14" cy="9" r="6" fill="currentColor" stroke="none" className="transition-transform duration-500 ease-settle group-hover:translate-y-2" />
      <path d="M3 24h22" />
    </svg>
    Download for Windows
  </a>
);
