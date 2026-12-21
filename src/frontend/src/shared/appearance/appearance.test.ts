import { describe, expect, it, vi } from 'vitest';
import {
  applyAppearance,
  defaultAppearance,
  readAppearance,
  storageKey,
  writeAppearance,
} from './appearance';

function storageWith(value: string | null) {
  return { getItem: vi.fn().mockReturnValue(value) };
}

describe('readAppearance', () => {
  it('returns the default when nothing is saved or storage is unavailable', () => {
    expect(readAppearance(storageWith(null))).toEqual(defaultAppearance);
    expect(readAppearance(null)).toEqual(defaultAppearance);
  });

  it('returns a saved appearance', () => {
    const storage = storageWith(
      JSON.stringify({ theme: 'dark', accent: 'teal' }),
    );

    expect(readAppearance(storage)).toEqual({ theme: 'dark', accent: 'teal' });
    expect(storage.getItem).toHaveBeenCalledWith(storageKey);
  });

  it('replaces only the unrecognised parts with defaults', () => {
    expect(
      readAppearance(
        storageWith(JSON.stringify({ theme: 'sepia', accent: 'rose' })),
      ),
    ).toEqual({ theme: 'system', accent: 'rose' });
    expect(
      readAppearance(storageWith(JSON.stringify({ theme: 'light' }))),
    ).toEqual({
      theme: 'light',
      accent: 'blue',
    });
  });

  it.each(['not json', '42', '"dark"', '[]', 'null'])(
    'ignores malformed saved value %s',
    (saved) => {
      expect(readAppearance(storageWith(saved))).toEqual(defaultAppearance);
    },
  );

  it('returns the default when storage throws', () => {
    const storage = {
      getItem: () => {
        throw new DOMException('Blocked', 'SecurityError');
      },
    };

    expect(readAppearance(storage)).toEqual(defaultAppearance);
  });
});

describe('writeAppearance', () => {
  it('saves the appearance under the storage key', () => {
    const setItem = vi.fn();

    writeAppearance({ setItem }, { theme: 'light', accent: 'violet' });

    expect(setItem).toHaveBeenCalledWith(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'violet' }),
    );
  });

  it('does not fail when storage is full, blocked or missing', () => {
    const full = {
      setItem: () => {
        throw new DOMException('Full', 'QuotaExceededError');
      },
    };

    expect(() => writeAppearance(full, defaultAppearance)).not.toThrow();
    expect(() => writeAppearance(null, defaultAppearance)).not.toThrow();
  });
});

describe('applyAppearance', () => {
  it('sets the theme and accent attributes that the tokens read', () => {
    const root = document.createElement('html');

    applyAppearance(root, { theme: 'dark', accent: 'rose' });

    expect(root).toHaveAttribute('data-theme', 'dark');
    expect(root).toHaveAttribute('data-accent', 'rose');
  });

  it('leaves the theme to the operating system when it is "system"', () => {
    const root = document.createElement('html');
    applyAppearance(root, { theme: 'light', accent: 'blue' });

    applyAppearance(root, { theme: 'system', accent: 'blue' });

    expect(root).not.toHaveAttribute('data-theme');
  });
});
