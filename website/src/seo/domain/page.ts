import { features } from '../../product/domain/product';
import { currentRelease, installerUrl, repository } from '../../distribution/domain/release';

const url = 'https://sundown.maximiliankielholz.de/';
const person = 'https://www.maximiliankielholz.de/#person';

export const page = {
  url,
  title: 'Sundown: free game launcher for all your PC games',
  description: 'Sundown is a free, open source game library for Windows. It puts your games from Steam, Epic, Riot and plain folders in one place.',
  image: `${url}og.png`,
  imageText: 'The word Sundown sinking behind mountains and a lake at dusk. The o is the setting sun, and a red panda watches it.',
};

type Node = { '@type': string; [key: string]: unknown };

export const structuredData = (): { '@context': string; '@graph': Node[] } => ({
  '@context': 'https://schema.org',
  '@graph': [
    { '@type': 'WebSite', '@id': `${url}#website`, url, name: 'Sundown', inLanguage: 'en', publisher: { '@id': person } },
    {
      '@type': 'SoftwareApplication',
      '@id': `${url}#software`,
      name: 'Sundown',
      alternateName: ['Codec', 'Sundown game launcher'],
      url,
      description: page.description,
      image: page.image,
      applicationCategory: 'GameApplication',
      applicationSubCategory: 'Game launcher',
      operatingSystem: 'Windows 10, Windows 11',
      softwareVersion: currentRelease.version,
      fileSize: currentRelease.size,
      downloadUrl: installerUrl(currentRelease),
      releaseNotes: `${repository}/releases`,
      license: 'https://opensource.org/licenses/MIT',
      isAccessibleForFree: true,
      featureList: features.map((f) => f.name),
      sameAs: repository,
      offers: { '@type': 'Offer', price: '0', priceCurrency: 'EUR' },
      author: { '@id': person },
      publisher: { '@id': person },
    },
    { '@type': 'Person', '@id': person, name: 'Maximilian Kielholz', url: 'https://www.maximiliankielholz.de/', sameAs: ['https://github.com/mkj777'] },
  ],
});
