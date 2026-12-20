import { describe, expect, it, vi } from 'vitest';
import { jsonResponse, unavailableProblem } from '../../test/responses';
import { ApiError, getJson } from './http';

const asString = (body: unknown) => String(body);

describe('getJson', () => {
  it('requests the relative path with a JSON Accept header and returns the parsed body', async () => {
    const fetchMock = vi.fn().mockResolvedValue(jsonResponse({ value: 'ok' }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getJson(
      '/api/v1/example',
      (body) => (body as { value: string }).value,
    );

    expect(result).toBe('ok');
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/v1/example',
      expect.objectContaining({ headers: { Accept: 'application/json' } }),
    );
  });

  it.each([
    'http://localhost:5012/api/v1/health',
    '//example.test/api/v1/health',
    '/other/path',
    'api/v1/health',
  ])(
    'refuses %s because API paths must be relative and under /api/',
    async (path) => {
      const fetchMock = vi.fn();
      vi.stubGlobal('fetch', fetchMock);

      await expect(getJson(path, asString)).rejects.toThrow(/relative/);
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  it('reports the detail of a Problem Details response', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockResolvedValue(
          jsonResponse(
            unavailableProblem,
            { status: 503 },
            'application/problem+json',
          ),
        ),
    );

    const error = await getJson('/api/v1/health', asString).catch(
      (e: unknown) => e,
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: 503,
      message: unavailableProblem.detail,
    });
  });

  it('falls back to the title when a Problem Details response has no detail', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockResolvedValue(
          jsonResponse(
            { title: 'Not Found', status: 404 },
            { status: 404 },
            'application/problem+json',
          ),
        ),
    );

    await expect(getJson('/api/v1/missing', asString)).rejects.toMatchObject({
      status: 404,
      message: 'Not Found',
    });
  });

  it('uses a generic message when an error response is not JSON', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockResolvedValue(
          new Response('<html>Bad gateway</html>', { status: 502 }),
        ),
    );

    await expect(getJson('/api/v1/health', asString)).rejects.toMatchObject({
      status: 502,
      message: 'The NEXUS API responded with status 502.',
    });
  });

  it('reports a network failure as an ApiError without a status', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockRejectedValue(new TypeError('Failed to fetch')),
    );

    const error = await getJson('/api/v1/health', asString).catch(
      (e: unknown) => e,
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: null,
      message: 'The NEXUS API could not be reached.',
    });
  });

  it('reports a body that fails parsing as an unexpected response', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(jsonResponse({ unexpected: true })),
    );
    const parse = () => {
      throw new Error('wrong shape');
    };

    await expect(getJson('/api/v1/health', parse)).rejects.toMatchObject({
      status: 200,
      message: 'The NEXUS API returned an unexpected response.',
    });
  });

  it('reports a success response that is not JSON as an unexpected response', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(new Response('not json', { status: 200 })),
    );

    await expect(getJson('/api/v1/health', asString)).rejects.toMatchObject({
      message: 'The NEXUS API returned an unexpected response.',
    });
  });

  it('rethrows an abort instead of wrapping it', async () => {
    const controller = new AbortController();
    const abortError = new DOMException('Aborted', 'AbortError');
    vi.stubGlobal(
      'fetch',
      vi.fn().mockImplementation(() => {
        controller.abort();
        return Promise.reject(abortError);
      }),
    );

    await expect(
      getJson('/api/v1/health', asString, controller.signal),
    ).rejects.toBe(abortError);
  });
});
