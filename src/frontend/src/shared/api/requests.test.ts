import { beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '../../test/responses';
import { clearAntiforgeryToken } from './antiforgery';
import { ApiError, requestJson, setUnauthorizedHandler } from './http';

const parseOk = (body: unknown) => body as { ok: boolean };

function problem(status: number, extra: object = {}) {
  return jsonResponse(
    { title: 'Problem', status, ...extra },
    { status },
    'application/problem+json',
  );
}

function tokenResponse(token: string) {
  return jsonResponse({ token });
}

/** A fetch that answers the token endpoint with numbered tokens, and everything else from `respond`. */
function stubFetch(respond: (path: string, init: RequestInit) => Response) {
  let tokens = 0;
  const fetchMock = vi.fn(
    async (input: RequestInfo | URL, init: RequestInit = {}) => {
      const path = String(input);
      if (path === '/api/v1/auth/antiforgery') {
        tokens += 1;
        return tokenResponse(`token-${tokens}`);
      }
      return respond(path, init);
    },
  );
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

const sent = (fetchMock: ReturnType<typeof stubFetch>, path: string) =>
  fetchMock.mock.calls.filter(([input]) => String(input) === path);

describe('requestJson with unsafe methods', () => {
  beforeEach(() => clearAntiforgeryToken());

  it('fetches an antiforgery token first and sends it with the JSON body', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ ok: true }));

    const result = await requestJson('PUT', '/api/v1/me/preferences', {
      body: { theme: 'dark', accent: 'teal' },
      parse: parseOk,
    });

    expect(result).toEqual({ ok: true });
    const call = sent(fetchMock, '/api/v1/me/preferences')[0];
    expect(call?.[0]).toBe('/api/v1/me/preferences');
    expect(call?.[1]).toMatchObject({
      method: 'PUT',
      body: JSON.stringify({ theme: 'dark', accent: 'teal' }),
      headers: {
        Accept: 'application/json',
        'Content-Type': 'application/json',
        'X-XSRF-TOKEN': 'token-1',
      },
    });
    expect(sent(fetchMock, '/api/v1/auth/antiforgery')).toHaveLength(1);
  });

  it('reuses one token for later requests and fetches it only once for concurrent ones', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ ok: true }));

    await Promise.all([
      requestJson('POST', '/api/v1/a', { parse: parseOk }),
      requestJson('POST', '/api/v1/b', { parse: parseOk }),
    ]);
    await requestJson('POST', '/api/v1/c', { parse: parseOk });

    expect(sent(fetchMock, '/api/v1/auth/antiforgery')).toHaveLength(1);
  });

  it('does not send a token with a GET request, and does not fetch one', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ ok: true }));

    await requestJson('GET', '/api/v1/example', { parse: parseOk });

    expect(sent(fetchMock, '/api/v1/auth/antiforgery')).toHaveLength(0);
    expect(fetchMock.mock.calls[0]?.[1]?.headers).not.toHaveProperty(
      'X-XSRF-TOKEN',
    );
  });

  it('fetches a new token after clearAntiforgeryToken, as happens after signing in and out', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ ok: true }));
    await requestJson('POST', '/api/v1/a', { parse: parseOk });

    clearAntiforgeryToken();
    await requestJson('POST', '/api/v1/b', { parse: parseOk });

    const tokens = sent(fetchMock, '/api/v1/a')
      .concat(sent(fetchMock, '/api/v1/b'))
      .map(
        ([, init]) => (init?.headers as Record<string, string>)['X-XSRF-TOKEN'],
      );
    expect(tokens).toEqual(['token-1', 'token-2']);
  });

  it('repeats the request once with a new token when the server rejects the token', async () => {
    let attempts = 0;
    const fetchMock = stubFetch(() => {
      attempts += 1;
      return attempts === 1
        ? problem(400, { code: 'antiforgery_token_invalid' })
        : jsonResponse({ ok: true });
    });

    const result = await requestJson('POST', '/api/v1/example', {
      parse: parseOk,
    });

    expect(result).toEqual({ ok: true });
    const tokens = sent(fetchMock, '/api/v1/example').map(
      ([, init]) => (init?.headers as Record<string, string>)['X-XSRF-TOKEN'],
    );
    expect(tokens).toEqual(['token-1', 'token-2']);
  });

  it('does not repeat the request a second time', async () => {
    const fetchMock = stubFetch(() =>
      problem(400, { code: 'antiforgery_token_invalid' }),
    );

    const error = await requestJson('POST', '/api/v1/example', {
      parse: parseOk,
    }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: 400,
      code: 'antiforgery_token_invalid',
    });
    expect(sent(fetchMock, '/api/v1/example')).toHaveLength(2);
  });

  it('does not repeat a request that failed for another reason', async () => {
    const fetchMock = stubFetch(() => problem(400, { code: 'something_else' }));

    await expect(
      requestJson('POST', '/api/v1/example', { parse: parseOk }),
    ).rejects.toMatchObject({ code: 'something_else' });

    expect(sent(fetchMock, '/api/v1/example')).toHaveLength(1);
  });

  it('does not remember a token fetch that failed', async () => {
    let tokenAttempts = 0;
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      if (String(input) === '/api/v1/auth/antiforgery') {
        tokenAttempts += 1;
        if (tokenAttempts === 1) throw new TypeError('Failed to fetch');
        return tokenResponse('token-ok');
      }
      return jsonResponse({ ok: true });
    });
    vi.stubGlobal('fetch', fetchMock);

    await expect(
      requestJson('POST', '/api/v1/example', { parse: parseOk }),
    ).rejects.toMatchObject({ status: null });
    await expect(
      requestJson('POST', '/api/v1/example', { parse: parseOk }),
    ).resolves.toEqual({ ok: true });
  });

  it('never writes the token to browser storage or cookies', async () => {
    stubFetch(() => jsonResponse({ ok: true }));
    const local = vi.spyOn(Storage.prototype, 'setItem');

    await requestJson('POST', '/api/v1/example', { parse: parseOk });

    expect(local).not.toHaveBeenCalled();
    expect(
      JSON.stringify({ ...window.localStorage, ...window.sessionStorage }),
    ).not.toContain('token-1');
    expect(document.cookie).toBe('');
  });

  it('accepts an empty 204 response', async () => {
    stubFetch(() => new Response(null, { status: 204 }));

    await expect(
      requestJson('POST', '/api/v1/auth/sign-out', { parse: () => 'done' }),
    ).resolves.toBe('done');
  });
});

describe('requestJson failures', () => {
  beforeEach(() => {
    clearAntiforgeryToken();
    setUnauthorizedHandler(null);
  });

  it('keeps the code and the field errors of a validation problem', async () => {
    stubFetch(() =>
      problem(400, {
        code: 'invalid',
        errors: { password: ['Too short.'], email: ['Wrong.', 'Also wrong.'] },
      }),
    );

    const error = await requestJson('POST', '/api/v1/example', {
      parse: parseOk,
    }).catch((e: unknown) => e as ApiError);

    expect(error).toMatchObject({
      status: 400,
      code: 'invalid',
      fieldErrors: {
        password: ['Too short.'],
        email: ['Wrong.', 'Also wrong.'],
      },
    });
  });

  it('reports a network failure with a null status', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockRejectedValue(new TypeError('Failed to fetch')),
    );

    await expect(
      requestJson('GET', '/api/v1/example', { parse: parseOk }),
    ).rejects.toMatchObject({
      status: null,
      message: 'The NEXUS API could not be reached.',
    });
  });

  it('tells the unauthorized handler once when a request that needs a session gets 401', async () => {
    stubFetch(() => problem(401));
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(
      requestJson('GET', '/api/v1/me/preferences', { parse: parseOk }),
    ).rejects.toMatchObject({ status: 401 });

    expect(handler).toHaveBeenCalledTimes(1);
  });

  it('does not tell the handler about a 401 that is the result of the request itself', async () => {
    stubFetch(() => problem(401, { code: 'invalid_credentials' }));
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(
      requestJson('POST', '/api/v1/auth/sign-in', {
        body: {},
        parse: parseOk,
        handleUnauthorized: false,
      }),
    ).rejects.toMatchObject({ status: 401, code: 'invalid_credentials' });

    expect(handler).not.toHaveBeenCalled();
  });

  it.each([403, 404, 429, 500])(
    'does not treat %s as an ended session',
    async (status) => {
      stubFetch(() => problem(status));
      const handler = vi.fn();
      setUnauthorizedHandler(handler);

      await expect(
        requestJson('GET', '/api/v1/example', { parse: parseOk }),
      ).rejects.toMatchObject({ status });

      expect(handler).not.toHaveBeenCalled();
    },
  );

  it('refuses a path that is not a relative API path, for unsafe methods too', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    await expect(
      requestJson('POST', 'https://evil.example/api/v1/x', { parse: parseOk }),
    ).rejects.toThrow(/relative/);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
