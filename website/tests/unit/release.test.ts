import { expect, test } from 'vitest';
import { currentRelease, installerUrl } from '../../src/distribution/domain/release';

test('US-132 the installer link always points to the latest release', () => {
  expect(installerUrl(currentRelease)).toBe(`https://github.com/mkj777/sundown/releases/latest/download/${currentRelease.installer}`);
});
