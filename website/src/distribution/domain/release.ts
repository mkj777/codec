export type Release = { version: string; size: string; installer: string };

export const repository = 'https://github.com/mkj777/codec';
export const firstSundown = '0.10.0';

export const currentRelease: Release = { version: '0.8.0', size: '82 MB', installer: 'Codec-win-Setup.exe' };

export const installerUrl = (release: Release) => `${repository}/releases/latest/download/${release.installer}`;

export const isStillCodec = (release: Release) => release.version.localeCompare(firstSundown, 'en', { numeric: true }) < 0;
