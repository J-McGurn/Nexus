import { expect, request, test } from '@playwright/test';
import {
  chooseAppearance,
  expectAppearance,
  password,
  register,
  serverPreferences,
  signOut,
  uniqueEmail,
} from './support';

// Journey 4. These tests talk to the real API in the real browser, and to the real API directly.

const origin = 'http://localhost:4180';

async function newApi() {
  return request.newContext({ baseURL: origin });
}

test.describe('Anonymous access and antiforgery', () => {
  test('anonymous users cannot reach the protected endpoints', async () => {
    const api = await newApi();

    for (const path of ['/api/v1/me', '/api/v1/me/preferences']) {
      const response = await api.get(path);
      expect(response.status(), path).toBe(401);
      expect(response.headers()['content-type']).toContain(
        'application/problem+json',
      );
      // The cookie handler's own answer carries a Location hint, but a 401 is never followed.
      expect(response.status()).toBeGreaterThanOrEqual(400);
    }
    await api.dispose();
  });

  test('unsafe requests without a valid antiforgery token fail', async () => {
    const api = await newApi();
    const email = uniqueEmail('csrf');
    const body = { email, password };

    // No token at all, for each of the anonymous unsafe endpoints.
    for (const path of [
      '/api/v1/auth/register',
      '/api/v1/auth/sign-in',
      '/api/v1/auth/sign-out',
    ]) {
      const response = await api.post(path, { data: body });
      expect(response.status(), path).toBe(400);
      expect(await response.json()).toMatchObject({
        code: 'antiforgery_token_invalid',
      });
    }

    // A token that is not one.
    const garbage = await api.post('/api/v1/auth/register', {
      data: body,
      headers: { 'X-XSRF-TOKEN': 'garbage' },
    });
    expect(garbage.status()).toBe(400);

    // A valid token for the anonymous identity registers and signs in.
    const first = await (await api.get('/api/v1/auth/antiforgery')).json();
    const registered = await api.post('/api/v1/auth/register', {
      data: body,
      headers: { 'X-XSRF-TOKEN': first.token },
    });
    expect(registered.status()).toBe(201);

    // That token was issued to the anonymous identity, so it is no use now that this session is signed in.
    const stale = await api.put('/api/v1/me/preferences', {
      data: { theme: 'dark', accent: 'teal' },
      headers: { 'X-XSRF-TOKEN': first.token },
    });
    expect(stale.status()).toBe(400);
    expect(await stale.json()).toMatchObject({
      code: 'antiforgery_token_invalid',
    });

    // A signed-in request without a token fails too, and one with a fresh token works.
    const missing = await api.put('/api/v1/me/preferences', {
      data: { theme: 'dark', accent: 'teal' },
    });
    expect(missing.status()).toBe(400);
    const second = await (await api.get('/api/v1/auth/antiforgery')).json();
    const saved = await api.put('/api/v1/me/preferences', {
      data: { theme: 'dark', accent: 'teal' },
      headers: { 'X-XSRF-TOKEN': second.token },
    });
    expect(saved.status()).toBe(200);
    await api.dispose();
  });

  test('a token from one browser session does not work in another', async () => {
    const one = await newApi();
    const two = await newApi();
    const tokenOne = await (await one.get('/api/v1/auth/antiforgery')).json();
    await two.get('/api/v1/auth/antiforgery');

    const response = await two.post('/api/v1/auth/sign-in', {
      data: { email: uniqueEmail('x'), password },
      headers: { 'X-XSRF-TOKEN': tokenOne.token },
    });

    expect(response.status()).toBe(400);
    await one.dispose();
    await two.dispose();
  });
});

test.describe('Cookies', () => {
  test('are HttpOnly, SameSite=Strict, persistent, and not readable from script', async ({
    page,
    context,
  }) => {
    await register(page, uniqueEmail('cookies'));

    const cookies = await context.cookies();
    const auth = cookies.find((cookie) => cookie.name === 'Nexus.Auth');
    const antiforgery = cookies.find(
      (cookie) => cookie.name === 'Nexus.Antiforgery',
    );
    for (const cookie of [auth, antiforgery]) {
      expect(cookie, 'the cookie exists').toBeDefined();
      expect(cookie?.httpOnly).toBe(true);
      expect(cookie?.sameSite).toBe('Strict');
      // Development is served over plain HTTP on localhost, so the cookie is not Secure there. It is Secure everywhere else.
      expect(cookie?.secure).toBe(false);
    }
    // Persistent, with an expiry about 14 days away.
    const days = ((auth?.expires ?? 0) - Date.now() / 1000) / 86_400;
    expect(days).toBeGreaterThan(13);
    expect(days).toBeLessThanOrEqual(14.1);
    expect(await page.evaluate(() => document.cookie)).not.toContain('Nexus');
  });

  test('sign-in survives a reload and a new tab', async ({ page, context }) => {
    await register(page, uniqueEmail('tabs'));

    await page.reload();
    await expect(
      page.getByRole('button', { name: 'Account', exact: true }),
    ).toBeVisible();
    const tab = await context.newPage();
    await tab.goto('/');
    await expect(
      tab.getByRole('button', { name: 'Account', exact: true }),
    ).toBeVisible();
  });

  test('are not sent on a request that another site starts (SameSite=Strict)', async ({
    page,
    context,
  }) => {
    await register(page, uniqueEmail('samesite'));

    // A page on a second origin that is a different site (127.0.0.1 is not localhost), with a link to the API.
    const other = await context.newPage();
    await other.goto('http://127.0.0.1:4180/sign-in');
    await other.evaluate(() => {
      const link = document.createElement('a');
      link.href = 'http://localhost:4180/api/v1/me';
      link.id = 'cross-site-link';
      link.textContent = 'cross-site link';
      document.body.append(link);
    });
    const [response] = await Promise.all([
      other.waitForResponse(
        (r) => r.url() === 'http://localhost:4180/api/v1/me',
      ),
      other.locator('#cross-site-link').click(),
    ]);
    // Followed from another site, the request carried no cookie and was not authenticated.
    expect(response.status()).toBe(401);
    expect((await response.request().allHeaders())['cookie']).toBeUndefined();

    // The same address followed from this site carries the cookie.
    const own = await context.newPage();
    await own.goto('http://localhost:4180/sign-in');
    const sameSite = await own.request.get('/api/v1/me');
    expect(sameSite.status()).toBe(200);
  });
});

test.describe('Sessions', () => {
  test('signing out ends the session in the browser, and the protected pages need signing in again', async ({
    page,
  }) => {
    await register(page, uniqueEmail('signout'));
    expect((await page.request.get('/api/v1/me')).status()).toBe(200);

    await signOut(page);

    expect((await page.request.get('/api/v1/me')).status()).toBe(401);
    expect((await page.request.get('/api/v1/me/preferences')).status()).toBe(
      401,
    );
    await page.goto('/');
    await expect(page).toHaveURL(/\/sign-in$/);
  });

  test('an ended session sends the user to sign in with a notice, and back to the page afterwards', async ({
    page,
    context,
  }) => {
    const email = uniqueEmail('ended');
    await register(page, email);
    await page.goto('/not-a-page');
    await expect(
      page.getByRole('heading', { name: 'Page not found' }),
    ).toBeVisible();

    // As far as the server can tell, a session whose cookie has expired and one whose cookie is gone are the same.
    // The server's own time limits are tested with a controllable clock in the backend tests.
    await context.clearCookies();
    await page.getByRole('button', { name: 'Appearance' }).click();
    await page.getByRole('radio', { name: 'Dark' }).check();

    await expect(
      page.getByRole('heading', { level: 1, name: 'Sign in' }),
    ).toBeVisible();
    await expect(page.getByRole('status')).toContainText(
      'Your session has ended',
    );
    await expect(page).toHaveURL(/\/sign-in\?returnTo=%2Fnot-a-page$/);

    await page.getByLabel('Email address').fill(email);
    await page.getByLabel('Password', { exact: false }).fill(password);
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page).toHaveURL(/\/not-a-page$/);
    await expect(
      page.getByRole('heading', { name: 'Page not found' }),
    ).toBeVisible();
  });

  test('a cookie that has been altered is rejected', async ({
    page,
    context,
  }) => {
    await register(page, uniqueEmail('tamper'));
    const cookies = await context.cookies();
    const auth = cookies.find((cookie) => cookie.name === 'Nexus.Auth')!;

    await context.clearCookies({ name: 'Nexus.Auth' });
    await context.addCookies([
      { ...auth, value: `${auth.value.slice(0, -4)}AAAA` },
    ]);

    expect((await page.request.get('/api/v1/me')).status()).toBe(401);
    await context.clearCookies({ name: 'Nexus.Auth' });
    await context.addCookies([{ ...auth, value: 'not-a-ticket' }]);
    expect((await page.request.get('/api/v1/me')).status()).toBe(401);
  });

  test('a server that cannot be reached leaves the dashboard usable and keeps the chosen appearance', async ({
    page,
    context,
  }) => {
    await register(page, uniqueEmail('offline'));
    await chooseAppearance(page, 'dark', 'rose');

    await context.route('**/api/v1/me/preferences', (route) =>
      route.abort('connectionfailed'),
    );
    await page.getByRole('button', { name: 'Appearance' }).click();
    await page.getByRole('radio', { name: 'Teal' }).check();

    await expect(page.getByRole('alert')).toContainText('could not be updated');
    await expectAppearance(page, 'dark', 'teal');
    await page.getByRole('button', { name: 'Done' }).click();
    await expect(
      page.getByRole('navigation', { name: 'Primary' }),
    ).toBeVisible();
  });
});

test.describe('Isolation', () => {
  test('one user cannot name or reach another user’s preferences', async ({
    browser,
  }) => {
    const contextA = await browser.newContext({ baseURL: origin });
    const contextB = await browser.newContext({ baseURL: origin });
    const a = await contextA.newPage();
    const b = await contextB.newPage();
    await register(a, uniqueEmail('isolation-a'));
    await chooseAppearance(a, 'dark', 'violet');
    const aId = (
      (await (await a.request.get('/api/v1/me')).json()) as { id: string }
    ).id;
    await register(b, uniqueEmail('isolation-b'));

    // No route takes a user identifier, so another user's record cannot be addressed at all.
    for (const path of [
      `/api/v1/users/${aId}/preferences`,
      `/api/v1/me/preferences/${aId}`,
      `/api/v1/preferences/${aId}`,
    ]) {
      expect((await b.request.get(path)).status(), path).toBe(404);
    }

    // An owner or user identifier in the body is not read.
    const token = (
      (await (await b.request.get('/api/v1/auth/antiforgery')).json()) as {
        token: string;
      }
    ).token;
    const forged = await b.request.put('/api/v1/me/preferences', {
      data: {
        theme: 'light',
        accent: 'rose',
        ownerId: aId,
        userId: aId,
        id: aId,
      },
      headers: { 'X-XSRF-TOKEN': token },
    });
    expect(forged.status()).toBe(200);
    expect(await serverPreferences(b)).toEqual({
      theme: 'light',
      accent: 'rose',
      isSaved: true,
      timeZoneId: null,
    });
    expect(await serverPreferences(a)).toEqual({
      theme: 'dark',
      accent: 'violet',
      isSaved: true,
      timeZoneId: null,
    });

    await signOut(a);
    await signOut(b);
    await contextA.close();
    await contextB.close();
  });
});
