import { describe, expect, it, vi } from 'vitest';
import {
  accountStorageKey,
  applyAppearance,
  clearAccountAppearance,
  defaultAppearance,
  readAccountAppearance,
  readAppearance,
  storageKey,
  writeAccountAppearance,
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

describe('the cached appearance of a signed-in user', () => {
  it('records whose it is, and is kept apart from the device appearance', () => {
    const store = new Map<string, string>();
    const storage = {
      getItem: (key: string) => store.get(key) ?? null,
      setItem: (key: string, value: string) => void store.set(key, value),
      removeItem: (key: string) => void store.delete(key),
    };

    writeAccountAppearance(storage, 'user-1', {
      theme: 'dark',
      accent: 'rose',
    });

    expect(readAccountAppearance(storage)).toEqual({
      userId: 'user-1',
      appearance: { theme: 'dark', accent: 'rose' },
    });
    expect(readAppearance(storage)).toEqual(defaultAppearance);
    expect([...store.keys()]).toEqual([accountStorageKey]);

    clearAccountAppearance(storage);
    expect(readAccountAppearance(storage)).toBeNull();
  });

  it.each([
    null,
    'not json',
    JSON.stringify({ theme: 'dark', accent: 'rose' }),
    JSON.stringify({ userId: '', theme: 'dark', accent: 'rose' }),
    JSON.stringify({ userId: 42, theme: 'dark', accent: 'rose' }),
  ])(
    'ignores a cache that does not say whose it is, or is malformed: %s',
    (saved) => {
      expect(readAccountAppearance({ getItem: () => saved })).toBeNull();
    },
  );

  it('replaces unrecognised parts with defaults, and survives blocked storage', () => {
    expect(
      readAccountAppearance({
        getItem: () =>
          JSON.stringify({ userId: 'u', theme: 'sepia', accent: 'rose' }),
      }),
    ).toEqual({ userId: 'u', appearance: { theme: 'system', accent: 'rose' } });
    const blocked = {
      setItem: () => {
        throw new DOMException('Blocked', 'SecurityError');
      },
      removeItem: () => {
        throw new DOMException('Blocked', 'SecurityError');
      },
    };
    expect(() =>
      writeAccountAppearance(blocked, 'u', defaultAppearance),
    ).not.toThrow();
    expect(() => clearAccountAppearance(blocked)).not.toThrow();
    expect(() => clearAccountAppearance(null)).not.toThrow();
  });
});
