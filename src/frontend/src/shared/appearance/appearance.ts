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

/** The browser storage key. The value is held on this device only, and is not personal data. */
export const storageKey = 'nexus.appearance';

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
  try {
    const saved: unknown = JSON.parse(storage?.getItem(storageKey) ?? 'null');
    if (typeof saved !== 'object' || saved === null) return defaultAppearance;
    const { theme, accent } = saved as Record<string, unknown>;
    return {
      theme: isOneOf(themes, theme) ? theme : defaultAppearance.theme,
      accent: isOneOf(accents, accent) ? accent : defaultAppearance.accent,
    };
  } catch {
    return defaultAppearance;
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
