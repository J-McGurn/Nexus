import { getJson, requestJson } from '../../shared/api/http';
import {
  isAccent,
  isTheme,
  type Appearance,
} from '../../shared/appearance/appearance';
import type { AccountAppearance } from '../../shared/appearance/AppearanceProvider';

const preferencesPath = '/api/v1/me/preferences';

/** Response of `GET` and `PUT /api/v1/me/preferences`. */
export interface PreferencesResponse {
  appearance: Appearance;
  /** False when the account has not saved any yet, and the values are the defaults. */
  isSaved: boolean;
}

export function parsePreferences(body: unknown): PreferencesResponse {
  if (typeof body !== 'object' || body === null) {
    throw new Error('The preferences are not an object.');
  }
  const { theme, accent, isSaved } = body as Record<string, unknown>;
  if (!isTheme(theme) || !isAccent(accent) || typeof isSaved !== 'boolean') {
    throw new Error('The preferences are missing or have an unknown value.');
  }
  return { appearance: { theme, accent }, isSaved };
}

/**
 * The appearance stored with an account. The user is never named in these requests: the server uses the one
 * the session belongs to. `userId` only identifies the account to the frontend, so it can tell accounts apart.
 */
export function createAccountAppearance(userId: string): AccountAppearance {
  return {
    userId,
    load: (signal) => getJson(preferencesPath, parsePreferences, signal),
    save: async (appearance) => {
      await requestJson('PUT', preferencesPath, {
        body: { theme: appearance.theme, accent: appearance.accent },
        parse: parsePreferences,
      });
    },
  };
}
