const API_PREFIX = '/api/';

/** A failed API call. `status` is null when no response was received. */
export class ApiError extends Error {
  readonly status: number | null;

  constructor(
    message: string,
    status: number | null = null,
    options?: ErrorOptions,
  ) {
    super(message, options);
    this.name = 'ApiError';
    this.status = status;
  }
}

/**
 * Sends a GET request to a relative `/api/...` path and returns the JSON body checked by `parse`.
 * `parse` receives the untrusted body and must throw if it does not have the expected shape.
 * Failures, including Problem Details responses, are reported as `ApiError`.
 */
export async function getJson<T>(
  path: string,
  parse: (body: unknown) => T,
  signal?: AbortSignal,
): Promise<T> {
  if (!path.startsWith(API_PREFIX)) {
    throw new Error(
      `API paths must be relative and start with "${API_PREFIX}".`,
    );
  }

  let response: Response;
  try {
    response = await fetch(path, {
      headers: { Accept: 'application/json' },
      signal,
    });
  } catch (cause) {
    if (signal?.aborted) {
      throw cause;
    }
    throw new ApiError('The NEXUS API could not be reached.', null, { cause });
  }

  if (!response.ok) {
    throw new ApiError(await describeFailure(response), response.status);
  }

  try {
    return parse(await response.json());
  } catch (cause) {
    throw new ApiError(
      'The NEXUS API returned an unexpected response.',
      response.status,
      { cause },
    );
  }
}

async function describeFailure(response: Response): Promise<string> {
  try {
    const body: unknown = await response.json();
    if (typeof body === 'object' && body !== null) {
      const { detail, title } = body as { detail?: unknown; title?: unknown };
      if (typeof detail === 'string' && detail.length > 0) return detail;
      if (typeof title === 'string' && title.length > 0) return title;
    }
  } catch {
    // The body was not JSON; fall through to the generic message.
  }
  return `The NEXUS API responded with status ${response.status}.`;
}
