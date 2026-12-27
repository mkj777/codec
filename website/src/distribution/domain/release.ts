export type Release = { version: string; size: string; installer: string };

export const repository = 'https://github.com/mkj777/sundown';

export const currentRelease: Release = { version: '0.10.0', size: '19 MB', installer: 'Sundown-win-Setup.exe' };

export const installerUrl = (release: Release) => `${repository}/releases/latest/download/${release.installer}`;
