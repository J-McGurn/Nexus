import { vi } from 'vitest';
import { FakeCalendar } from './fakeCalendar';
import { FakeModules } from './fakeModules';
import { FakeNotes } from './fakeNotes';
import { jsonResponse } from './responses';

export interface FakeAccount {
  id: string;
  email: string;
  password: string;
  preferences: {
    theme: string;
    accent: string;
    timeZoneId?: string | null;
  } | null;
}

export type HealthMode =
  'healthy' | 'unavailable' | 'pending' | 'network-error';

export interface FakeApiOptions {
  /** The account that is signed in at the start. Null starts anonymous. */
  signedInAs?: FakeAccount | null;
  /** Further accounts that exist on the server. */
  accounts?: FakeAccount[];
  health?: HealthMode;
  /** Makes every request for preferences fail with a network error. */
  preferencesDown?: boolean;
  /** Allows registration. The default is true. */
  registrationEnabled?: boolean;
}

export interface RecordedRequest {
  method: string;
  path: string;
  body: unknown;
  token: string | null;
}

export const defaultAccount: FakeAccount = {
  id: '11111111-1111-4111-8111-111111111111',
  email: 'ada@example.test',
  password: 'correct horse battery',
  preferences: null,
};

export const otherAccount: FakeAccount = {
  id: '22222222-2222-4222-8222-222222222222',
  email: 'grace@example.test',
  password: 'another long passphrase',
  preferences: { theme: 'dark', accent: 'rose' },
};

function problem(status: number, title: string, extra: object = {}): Response {
  return jsonResponse(
    { title, status, ...extra },
    { status },
    'application/problem+json',
  );
}

/**
 * A stand-in for the NEXUS API, as the browser sees it, in the unit tests. It keeps state like the real one: accounts,
 * the session, saved preferences, and antiforgery tokens that are bound to the identity they were issued for. It
 * records every request, so tests can check what was sent and in which order.
 */
export class FakeApi {
  readonly requests: RecordedRequest[] = [];
  readonly accounts = new Map<string, FakeAccount>();
  current: FakeAccount | null;
  health: HealthMode;
  preferencesDown: boolean;
  private tokenCount = 0;
  /** Projects and tasks, kept per account. */
  readonly modules = new FakeModules();
  /** Folders and notes, kept per account. */
  readonly notes = new FakeNotes(() => this.modules.projects);
  /** Calendars and events, with the dates of the tasks and projects. */
  readonly calendar = new FakeCalendar(this.modules);
  private interceptions: {
    method: string;
    path: RegExp;
    respond: (request: RecordedRequest) => Promise<Response> | Response;
  }[] = [];
  private readonly registrationEnabled: boolean;

  constructor(options: FakeApiOptions = {}) {
    for (const account of [
      defaultAccount,
      otherAccount,
      ...(options.accounts ?? []),
      ...(options.signedInAs ? [options.signedInAs] : []),
    ]) {
      this.accounts.set(account.email, { ...account });
    }
    this.current = options.signedInAs
      ? (this.accounts.get(options.signedInAs.email) ?? null)
      : null;
    this.health = options.health ?? 'healthy';
    this.preferencesDown = options.preferencesDown ?? false;
    this.registrationEnabled = options.registrationEnabled ?? true;
  }

  /** The requests that were sent to a path, in order. */
  to(path: string, method?: string): RecordedRequest[] {
    return this.requests.filter(
      (request) =>
        request.path === path && (!method || request.method === method),
    );
  }

  /**
   * Answers the next request that matches with something else. The path is matched with its query string.
   * A thrown error is a network failure.
   */
  once(
    method: string,
    path: RegExp,
    respond: (request: RecordedRequest) => Promise<Response> | Response,
  ) {
    this.interceptions.push({ method, path, respond });
  }

  /** Makes the next request that matches wait. The function it returns lets it through. */
  holdOnce(method: string, path: RegExp): () => void {
    let release = () => {};
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    this.once(method, path, async (request) => {
      await gate;
      return this.handle(method, request.path, request.body, request.token);
    });
    return () => release();
  }

  /** The requests with a method whose path, with its query string, matches. */
  matching(method: string, path: RegExp): RecordedRequest[] {
    return this.requests.filter(
      (request) => request.method === method && path.test(request.path),
    );
  }

  /** Ends the session on the server, as an expiry does. The browser finds out on its next request. */
  expireSession() {
    this.current = null;
  }

  readonly fetch = vi.fn(
    async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const path = typeof input === 'string' ? input : input.toString();
      const method = (init?.method ?? 'GET').toUpperCase();
      const headers = new Headers(init?.headers);
      const body =
        typeof init?.body === 'string'
          ? (JSON.parse(init.body) as unknown)
          : init?.body instanceof FormData
            ? init.body
            : undefined;
      const request = {
        method,
        path,
        body,
        token: headers.get('X-XSRF-TOKEN'),
      };
      this.requests.push(request);
      const index = this.interceptions.findIndex(
        (entry) => entry.method === method && entry.path.test(path),
      );
      if (index >= 0) {
        const [entry] = this.interceptions.splice(index, 1);
        return entry!.respond(request);
      }
      return this.handle(method, path, body, headers.get('X-XSRF-TOKEN'));
    },
  );

  private identity() {
    return this.current?.id ?? 'anonymous';
  }

  private handle(
    method: string,
    path: string,
    body: unknown,
    token: string | null,
  ): Promise<Response> | Response {
    if (path === '/api/v1/health') return this.healthResponse();
    if (path === '/api/v1/auth/antiforgery') {
      this.tokenCount += 1;
      return jsonResponse({
        token: `token:${this.identity()}:${this.tokenCount}`,
      });
    }

    const unsafe = method !== 'GET';
    if (unsafe && !(token?.startsWith(`token:${this.identity()}:`) ?? false)) {
      return problem(400, 'The request could not be verified', {
        code: 'antiforgery_token_invalid',
      });
    }

    const input = (body ?? {}) as Record<string, unknown>;
    if (/^\/api\/v1\/calendars?(\/|\?|$)/.test(path)) {
      if (!this.current) return problem(401, 'Unauthorized');
      const url = new URL(path, 'http://fake.test');
      const zone = this.current.preferences?.timeZoneId ?? 'UTC';
      return this.calendar.handle(this.current.id, method, url, input, zone);
    }
    if (/^\/api\/v1\/(projects|tasks)(\/|\?|$)/.test(path)) {
      if (!this.current) return problem(401, 'Unauthorized');
      const url = new URL(path, 'http://fake.test');
      const project = /^\/api\/v1\/projects\/([^/]+)$/.exec(url.pathname)?.[1];
      if (method === 'DELETE' && project) this.notes.clearProject(project);
      return this.modules.handle(this.current.id, method, url, input);
    }
    if (/^\/api\/v1\/(notes|note-folders)(\/|\?|$)/.test(path)) {
      if (!this.current) return problem(401, 'Unauthorized');
      const url = new URL(path, 'http://fake.test');
      return this.notes.handle(this.current.id, method, url, input);
    }
    switch (`${method} ${path}`) {
      case 'GET /api/v1/me':
        return this.current
          ? jsonResponse({ id: this.current.id, email: this.current.email })
          : problem(401, 'Unauthorized');
      case 'POST /api/v1/auth/sign-in': {
        const account = this.accounts.get(String(input.email));
        if (!account || account.password !== input.password) {
          return problem(401, 'Sign-in failed', {
            code: 'invalid_credentials',
          });
        }
        this.current = account;
        return jsonResponse({ id: account.id, email: account.email });
      }
      case 'POST /api/v1/auth/register': {
        if (!this.registrationEnabled) return problem(404, 'Not Found');
        const email = String(input.email);
        const password = String(input.password);
        if (this.accounts.has(email)) {
          return problem(409, 'Email address already registered', {
            code: 'email_already_registered',
          });
        }
        if (password.length < 12) {
          return jsonResponse(
            {
              title: 'One or more validation errors occurred.',
              status: 400,
              errors: {
                password: ['The password must be at least 12 characters.'],
              },
            },
            { status: 400 },
            'application/problem+json',
          );
        }
        const account: FakeAccount = {
          id: crypto.randomUUID(),
          email,
          password,
          preferences: null,
        };
        this.accounts.set(email, account);
        this.current = account;
        return jsonResponse({ id: account.id, email }, { status: 201 });
      }
      case 'POST /api/v1/auth/sign-out':
        this.current = null;
        return new Response(null, { status: 204 });
      case 'GET /api/v1/me/preferences':
        return this.preferences(() =>
          jsonResponse(
            this.current!.preferences
              ? { ...this.current!.preferences, isSaved: true }
              : { theme: 'system', accent: 'blue', isSaved: false },
          ),
        );
      case 'PUT /api/v1/me/preferences':
        return this.preferences(() => {
          // A time zone that is left out keeps the saved one, as in the real API.
          const timeZoneId =
            (input.timeZoneId as string | undefined) ??
            this.current!.preferences?.timeZoneId;
          this.current!.preferences = {
            theme: String(input.theme),
            accent: String(input.accent),
            ...(timeZoneId ? { timeZoneId } : {}),
          };
          return jsonResponse({ ...this.current!.preferences, isSaved: true });
        });
      default:
        return problem(404, 'Not Found');
    }
  }

  private preferences(respond: () => Response): Response {
    if (!this.current) return problem(401, 'Unauthorized');
    if (this.preferencesDown) throw new TypeError('Failed to fetch');
    return respond();
  }

  private healthResponse(): Promise<Response> | Response {
    switch (this.health) {
      case 'healthy':
        return jsonResponse({
          status: 'Healthy',
          checks: { database: 'Healthy' },
        });
      case 'unavailable':
        return problem(503, 'Service unavailable', {
          detail:
            'A required dependency, such as the database, is not reachable.',
        });
      case 'network-error':
        throw new TypeError('Failed to fetch');
      case 'pending':
        return new Promise<Response>(() => {});
    }
  }
}

/** Replaces `fetch` with a fake API for the test. Vitest restores it afterwards. */
export function stubApi(options: FakeApiOptions = {}): FakeApi {
  const api = new FakeApi(options);
  vi.stubGlobal('fetch', api.fetch);
  return api;
}
