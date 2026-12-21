/** The header that carries the antiforgery token on every unsafe request. */
export const antiforgeryHeaderName = 'X-XSRF-TOKEN';

/** The `code` of the Problem Details response that the server sends for a missing or invalid token. */
export const antiforgeryFailureCode = 'antiforgery_token_invalid';

const tokenPath = '/api/v1/auth/antiforgery';

/**
 * The token is kept in memory only, never in browser storage or a cookie that script can read. A token is bound
 * to the identity it was issued for, so it is forgotten after signing in and out, and a page reload loses it.
 * The pending request is kept rather than the value, so that concurrent requests share one fetch.
 */
let pending: Promise<string> | null = null;

export function getAntiforgeryToken(): Promise<string> {
  if (pending) return pending;
  const request = fetchToken().catch((error: unknown) => {
    // A failed or cancelled fetch must not be remembered, or every later request would fail with it.
    if (pending === request) pending = null;
    throw error;
  });
  pending = request;
  return request;
}

/** Forgets the token. The next unsafe request fetches a new one. */
export function clearAntiforgeryToken() {
  pending = null;
}

// The fetch is not tied to one request's abort signal, because concurrent requests share it.
async function fetchToken(): Promise<string> {
  const response = await fetch(tokenPath, {
    headers: { Accept: 'application/json' },
  });
  if (!response.ok) {
    throw new Error(
      `The antiforgery token could not be fetched (${response.status}).`,
    );
  }
  const body: unknown = await response.json();
  const token =
    typeof body === 'object' && body !== null
      ? (body as { token?: unknown }).token
      : undefined;
  if (typeof token !== 'string' || token.length === 0) {
    throw new Error('The antiforgery token response had no token.');
  }
  return token;
}
