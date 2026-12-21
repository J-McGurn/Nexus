/** The query parameter that carries the page to return to after signing in. */
export const returnToParameter = 'returnTo';

/**
 * Returns the path to go to after signing in, or `/` when the requested one is not safe. Only a path within this
 * application is accepted: it must start with a single `/` and must not be able to point at another site, so a
 * link such as `?returnTo=//evil.example` or `?returnTo=https://evil.example` cannot send the user elsewhere.
 */
export function safeReturnPath(requested: string | null | undefined): string {
  if (!requested) return '/';
  if (!requested.startsWith('/') || requested.startsWith('//')) return '/';
  const hasControlCharacter = [...requested].some((character) => {
    const code = character.charCodeAt(0);
    return code < 0x20 || code === 0x7f;
  });
  if (requested.includes('\\') || hasControlCharacter) return '/';
  // The authentication pages are not somewhere to return to.
  if (/^\/(sign-in|register)(\/|\?|#|$)/.test(requested)) return '/';
  return requested;
}

/** The sign-in address that returns to `path` afterwards. The home page needs no parameter. */
export function signInPath(path: string): string {
  const safe = safeReturnPath(path);
  return safe === '/'
    ? '/sign-in'
    : `/sign-in?${returnToParameter}=${encodeURIComponent(safe)}`;
}
