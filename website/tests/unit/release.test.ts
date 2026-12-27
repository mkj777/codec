import { expect, test } from 'vitest';
import { currentRelease, installerUrl, isStillCodec } from '../../src/distribution/domain/release';

test('US-132 the installer link always points to the latest release', () => {
  expect(installerUrl(currentRelease)).toBe(`https://github.com/mkj777/codec/releases/latest/download/${currentRelease.installer}`);
});

test('US-132 a release before 0.10.0 still carries the old name', () => {
  expect(isStillCodec({ ...currentRelease, version: '0.8.0' })).toBe(true);
  expect(isStillCodec({ ...currentRelease, version: '0.10.0' })).toBe(false);
  expect(isStillCodec({ ...currentRelease, version: '1.0.0' })).toBe(false);
});
