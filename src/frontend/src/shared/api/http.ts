import {
  antiforgeryFailureCode,
  antiforgeryHeaderName,
  clearAntiforgeryToken,
  getAntiforgeryToken,
} from './antiforgery';

const API_PREFIX = '/api/';

/** A failed API call. `status` is null when no response was received. */
export class ApiError extends Error {
  readonly status: number | null;
  /** The machine-readable `code` of a Problem Details response, when it has one. */
  readonly code: string | null;
  /** Validation messages by field name, from a validation Problem Details response. */
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;

  constructor(
    message: string,
    status: number | null = null,
    options?: ErrorOptions & {
      code?: string | null;
      fieldErrors?: Record<string, readonly string[]>;
    },
  ) {
    super(message, options);
    this.name = 'ApiError';
    this.status = status;
    this.code = options?.code ?? null;
    this.fieldErrors = options?.fieldErrors ?? {};
  }
}

type UnauthorizedHandler = () => void;
let unauthorizedHandler: UnauthorizedHandler | null = null;

/**
 * Registers the one function that is told when a request that needed a session was answered with 401,
 * which means the session has ended. Requests that report 401 as part of their normal result, such as
 * sign-in with a wrong password, opt out with `handleUnauthorized: false`. Pass null to remove it.
 */
export function setUnauthorizedHandler(handler: UnauthorizedHandler | null) {
  unauthorizedHandler = handler;
}

export interface RequestOptions<T> {
  /** Checks the untrusted JSON body and returns it typed. It must throw if the shape is wrong. */
  parse: (body: unknown) => T;
  /** The request body. It is sent as JSON, except a `FormData`, which is sent as multipart. */
  body?: unknown;
  signal?: AbortSignal;
  /** Set to false for a request whose 401 is its own result and not a sign that the session ended. */
  handleUnauthorized?: boolean;
}

const unsafeMethods = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

/**
 * Sends a request to a relative `/api/...` path and returns the JSON body checked by `parse`.
 * Unsafe methods carry the antiforgery token, which is fetched when needed. If the server rejects the
 * token, a new one is fetched and the request is repeated once, which is safe because the rejected
 * request had no effect. Failures, including Problem Details responses, are reported as `ApiError`.
 */
export async function requestJson<T>(
  method: 'GET' | 'POST' | 'PUT' | 'DELETE',
  path: string,
  options: RequestOptions<T>,
): Promise<T> {
  if (!path.startsWith(API_PREFIX)) {
    throw new Error(
      `API paths must be relative and start with "${API_PREFIX}".`,
    );
  }
  const { parse, body, signal, handleUnauthorized = true } = options;
  const unsafe = unsafeMethods.has(method);

  let response = await send(method, path, body, unsafe, signal);
  if (unsafe && (await isAntiforgeryRejection(response))) {
    clearAntiforgeryToken();
    response = await send(method, path, body, unsafe, signal);
  }

  if (!response.ok) {
    const failure = await describeFailure(response);
    if (response.status === 401 && handleUnauthorized) {
      unauthorizedHandler?.();
    }
    throw new ApiError(failure.message, response.status, failure);
  }

  if (response.status === 204) {
    return parse(undefined);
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

/** Sends a GET request. A shortcut for `requestJson`. */
export function getJson<T>(
  path: string,
  parse: (body: unknown) => T,
  signal?: AbortSignal,
  options?: { handleUnauthorized?: boolean },
): Promise<T> {
  return requestJson('GET', path, { parse, signal, ...options });
}

async function send(
  method: string,
  path: string,
  body: unknown,
  unsafe: boolean,
  signal: AbortSignal | undefined,
): Promise<Response> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  // The browser writes the content type of a form itself, with the boundary between its parts.
  const form = body instanceof FormData ? body : null;
  if (body !== undefined && !form) headers['Content-Type'] = 'application/json';
  try {
    if (unsafe) headers[antiforgeryHeaderName] = await getAntiforgeryToken();
    return await fetch(path, {
      method,
      headers,
      body: form ?? (body === undefined ? undefined : JSON.stringify(body)),
      signal,
    });
  } catch (cause) {
    if (signal?.aborted) {
      throw cause;
    }
    if (cause instanceof ApiError) throw cause;
    throw new ApiError('The NEXUS API could not be reached.', null, { cause });
  }
}

async function isAntiforgeryRejection(response: Response): Promise<boolean> {
  if (response.status !== 400) return false;
  return (
    (await describeFailure(response.clone())).code === antiforgeryFailureCode
  );
}

interface Failure {
  message: string;
  code: string | null;
  fieldErrors: Record<string, string[]>;
}

async function describeFailure(response: Response): Promise<Failure> {
  const failure: Failure = {
    message: `The NEXUS API responded with status ${response.status}.`,
    code: null,
    fieldErrors: {},
  };
  try {
    const body: unknown = await response.json();
    if (typeof body === 'object' && body !== null) {
      const { detail, title, code, errors } = body as {
        detail?: unknown;
        title?: unknown;
        code?: unknown;
        errors?: unknown;
      };
      if (typeof detail === 'string' && detail.length > 0) {
        failure.message = detail;
      } else if (typeof title === 'string' && title.length > 0) {
        failure.message = title;
      }
      if (typeof code === 'string') failure.code = code;
      if (typeof errors === 'object' && errors !== null) {
        for (const [field, messages] of Object.entries(errors)) {
          if (Array.isArray(messages)) {
            failure.fieldErrors[field] = messages.filter(
              (message): message is string => typeof message === 'string',
            );
          }
        }
      }
    }
  } catch {
    // The body was not JSON; fall through to the generic message.
  }
  return failure;
}
