import { ApiError, getJson, requestJson } from '../../shared/api/http';

/** The signed-in user, from `GET /api/v1/me`. Only the identifier and the address are exposed. */
export interface CurrentUser {
  id: string;
  email: string;
}

export function parseCurrentUser(body: unknown): CurrentUser {
  if (typeof body !== 'object' || body === null) {
    throw new Error('The current user is not an object.');
  }
  const { id, email } = body as { id?: unknown; email?: unknown };
  if (typeof id !== 'string' || id.length === 0 || typeof email !== 'string') {
    throw new Error('The current user is missing its id or email.');
  }
  return { id, email };
}

/**
 * The signed-in user, or null when there is no session. A 401 here is the normal answer for an anonymous
 * visitor, so it does not count as an ended session.
 */
export async function fetchCurrentUser(
  signal?: AbortSignal,
): Promise<CurrentUser | null> {
  try {
    return await getJson('/api/v1/me', parseCurrentUser, signal, {
      handleUnauthorized: false,
    });
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null;
    throw error;
  }
}

// A wrong password is a 401 that is the request's own result, so the central handler must not treat it as an expired session.
export function signInRequest(
  email: string,
  password: string,
): Promise<CurrentUser> {
  return requestJson('POST', '/api/v1/auth/sign-in', {
    body: { email, password },
    parse: parseCurrentUser,
    handleUnauthorized: false,
  });
}

export function registerRequest(
  email: string,
  password: string,
): Promise<CurrentUser> {
  return requestJson('POST', '/api/v1/auth/register', {
    body: { email, password },
    parse: parseCurrentUser,
    handleUnauthorized: false,
  });
}

export function signOutRequest(): Promise<void> {
  return requestJson('POST', '/api/v1/auth/sign-out', {
    parse: () => undefined,
    handleUnauthorized: false,
  });
}
