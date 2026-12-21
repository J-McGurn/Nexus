/** The colour scheme: follow the operating system, or force one. */
export const themes = ['system', 'light', 'dark'] as const;
export type Theme = (typeof themes)[number];

/** Accent colour presets. Each one is a group of tokens in `styles/tokens.css`. */
export const accents = ['blue', 'teal', 'violet', 'rose'] as const;
export type Accent = (typeof accents)[number];

export interface Appearance {
  theme: Theme;
  accent: Accent;
}

export const defaultAppearance: Appearance = {
  theme: 'system',
  accent: 'blue',
};

/**
 * The browser storage key of the device appearance: what an anonymous visitor chose on this device. The value is
 * held on this device only, and is not personal data.
 */
export const storageKey = 'nexus.appearance';

/**
 * The browser storage key of the signed-in user's appearance, kept so that the page can paint it before the
 * account's preferences arrive. It records whose it is, so that another account never starts from it. It is removed
 * when the user signs out, and it is a cache: the account's preferences on the server are the authority.
 */
export const accountStorageKey = 'nexus.appearance.account';

function isOneOf<Value extends string>(
  values: readonly Value[],
  candidate: unknown,
): candidate is Value {
  return values.some((value) => value === candidate);
}

/**
 * Reads the saved appearance. Anything missing, malformed or unrecognised falls back to the
 * default, so a bad value in storage can never break the page.
 */
export function readAppearance(
  storage: Pick<Storage, 'getItem'> | null,
): Appearance {
  return readSaved(storage, storageKey)?.appearance ?? defaultAppearance;
}

/** True when `candidate` is a theme this application knows. */
export function isTheme(candidate: unknown): candidate is Theme {
  return isOneOf(themes, candidate);
}

/** True when `candidate` is an accent this application knows. */
export function isAccent(candidate: unknown): candidate is Accent {
  return isOneOf(accents, candidate);
}

function readSaved(
  storage: Pick<Storage, 'getItem'> | null,
  key: string,
): { appearance: Appearance; userId: unknown } | null {
  try {
    const saved: unknown = JSON.parse(storage?.getItem(key) ?? 'null');
    if (typeof saved !== 'object' || saved === null) return null;
    const { theme, accent, userId } = saved as Record<string, unknown>;
    return {
      appearance: {
        theme: isTheme(theme) ? theme : defaultAppearance.theme,
        accent: isAccent(accent) ? accent : defaultAppearance.accent,
      },
      userId,
    };
  } catch {
    return null;
  }
}

/** The cached appearance of the signed-in user, and whose it is, or null when there is none. */
export function readAccountAppearance(
  storage: Pick<Storage, 'getItem'> | null,
): { userId: string; appearance: Appearance } | null {
  const saved = readSaved(storage, accountStorageKey);
  if (!saved || typeof saved.userId !== 'string' || saved.userId === '') {
    return null;
  }
  return { userId: saved.userId, appearance: saved.appearance };
}

export function writeAccountAppearance(
  storage: Pick<Storage, 'setItem'> | null,
  userId: string,
  appearance: Appearance,
): void {
  try {
    storage?.setItem(
      accountStorageKey,
      JSON.stringify({ userId, ...appearance }),
    );
  } catch {
    // Not caching is acceptable: the page just paints the device appearance first.
  }
}

export function clearAccountAppearance(
  storage: Pick<Storage, 'removeItem'> | null,
): void {
  try {
    storage?.removeItem(accountStorageKey);
  } catch {
    // Storage is blocked, so nothing was cached.
  }
}

/** Saves the appearance. Storage can be unavailable or full, in which case the choice lasts for this visit only. */
export function writeAppearance(
  storage: Pick<Storage, 'setItem'> | null,
  appearance: Appearance,
): void {
  try {
    storage?.setItem(storageKey, JSON.stringify(appearance));
  } catch {
    // Not saving is acceptable: the appearance still applies until the page is closed.
  }
}

/**
 * Applies the appearance to the root element, where `styles/tokens.css` reads it. With the system
 * theme there is no `data-theme`, so the operating system setting decides.
 */
export function applyAppearance(root: HTMLElement, appearance: Appearance) {
  if (appearance.theme === 'system') {
    root.removeAttribute('data-theme');
  } else {
    root.setAttribute('data-theme', appearance.theme);
  }
  root.setAttribute('data-accent', appearance.accent);
}

/** The browser's local storage, or null where it cannot be reached (for example when blocked by the user). */
export function getLocalStorage(): Storage | null {
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}
