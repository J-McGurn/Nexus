import { createRequire } from 'node:module';
import { expect, type Locator, type Page } from '@playwright/test';
import { FakeCalendar } from '../src/test/fakeCalendar';
import { FakeModules } from '../src/test/fakeModules';
import { FakeNotes } from '../src/test/fakeNotes';

const axeSource = createRequire(import.meta.url).resolve('axe-core/axe.min.js');

export const storageKey = 'nexus.appearance';
export const accountStorageKey = 'nexus.appearance.account';

export type Theme = 'system' | 'light' | 'dark';
export type Accent = 'blue' | 'teal' | 'violet' | 'rose';

export const accents: readonly Accent[] = ['blue', 'teal', 'violet', 'rose'];

/** What the page's colours resolve to, in the form the browser reports them. Taken from tokens.css. */
export const background = {
  light: 'rgb(244, 246, 248)',
  dark: 'rgb(14, 17, 22)',
};

export const accentColour: Record<'light' | 'dark', Record<Accent, string>> = {
  light: {
    blue: 'rgb(29, 78, 216)',
    teal: 'rgb(15, 118, 110)',
    violet: 'rgb(109, 40, 217)',
    rose: 'rgb(190, 18, 60)',
  },
  dark: {
    blue: 'rgb(143, 176, 255)',
    teal: 'rgb(45, 212, 191)',
    violet: 'rgb(196, 181, 253)',
    rose: 'rgb(253, 164, 175)',
  },
};

export type HealthMode = 'healthy' | 'unavailable' | 'pending';

export const stubbedUser = {
  id: '11111111-1111-4111-8111-111111111111',
  email: 'ada@example.test',
};

/**
 * Stubs the session endpoints with a signed-in user and an account that remembers its preferences, as the real
 * ones do, so that the interface tests need neither the backend nor the database. The tests that prove the
 * real API and database are in `e2e/integration`.
 */
export async function stubSession(
  page: Page,
  preferences: { theme: Theme; accent: Accent } | null = null,
) {
  let saved = preferences;
  await page.route('**/api/v1/me', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(stubbedUser),
    }),
  );
  await page.route('**/api/v1/auth/antiforgery', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ token: 'stub-token' }),
    }),
  );
  await page.route('**/api/v1/me/preferences', async (route) => {
    const request = route.request();
    if (request.method() === 'PUT') {
      saved = request.postDataJSON() as { theme: Theme; accent: Accent };
    }
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(
        saved
          ? { ...saved, isSaved: true }
          : { theme: 'system', accent: 'blue', isSaved: false },
      ),
    });
  });
}

/**
 * Stubs the health endpoint, and a signed-in session, so the tests need neither the backend nor the database.
 * In `pending` mode the request never completes, which holds the system status card in its loading state.
 */
export async function stubHealth(page: Page, mode: HealthMode = 'healthy') {
  await stubSession(page);
  await page.route('**/api/v1/health', async (route) => {
    if (mode === 'pending') return;
    if (mode === 'unavailable') {
      await route.fulfill({
        status: 503,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'Service unavailable',
          status: 503,
          detail:
            'A required dependency, such as the database, is not reachable.',
        }),
      });
      return;
    }
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        status: 'Healthy',
        checks: { database: 'Healthy' },
      }),
    });
  });
}

/**
 * Stubs the session, the health endpoint and the project and task routes. The routes are the same stateful fake
 * that the unit tests use, so what a test creates is there when the page asks again, also after a reload.
 */
export async function stubModules(page: Page, fake = new FakeModules()) {
  await stubHealth(page);
  await page.route(/\/api\/v1\/(projects|tasks)(\/|\?|$)/, async (route) => {
    const request = route.request();
    const response = fake.handle(
      stubbedUser.id,
      request.method(),
      new URL(request.url()),
      (request.postDataJSON() ?? {}) as Record<string, unknown>,
    );
    await route.fulfill({
      status: response.status,
      headers: Object.fromEntries(response.headers),
      body: await response.text(),
    });
  });
  return fake;
}

/**
 * Stubs the session and the note routes with the stateful fake that the unit tests use. Uploads are not stubbed: the
 * journeys with attachments run against the real API.
 */
export async function stubNotes(page: Page, modules = new FakeModules()) {
  await stubModules(page, modules);
  const notes = new FakeNotes(() => modules.projects);
  await page.route(
    /\/api\/v1\/(notes|note-folders)(\/|\?|$)/,
    async (route) => {
      const request = route.request();
      const response = notes.handle(
        stubbedUser.id,
        request.method(),
        new URL(request.url()),
        (request.postDataJSON() ?? {}) as Record<string, unknown>,
      );
      await route.fulfill({
        status: response.status,
        headers: Object.fromEntries(response.headers),
        body: await response.text(),
      });
    },
  );
  return notes;
}

/**
 * Stubs the session and the calendar routes with the stateful fake that the unit tests use, over the same projects and
 * tasks as their own pages show.
 */
export async function stubCalendar(page: Page, modules = new FakeModules()) {
  await stubModules(page, modules);
  const calendar = new FakeCalendar(modules);
  await page.route(/\/api\/v1\/calendars?(\/|\?|$)/, async (route) => {
    const request = route.request();
    const response = calendar.handle(
      stubbedUser.id,
      request.method(),
      new URL(request.url()),
      (request.postDataJSON() ?? {}) as Record<string, unknown>,
      'Europe/London',
    );
    await route.fulfill({
      status: response.status,
      headers: Object.fromEntries(response.headers),
      body: response.status === 204 ? '' : await response.text(),
    });
  });
  return calendar;
}

/** Whether the page can be scrolled sideways, which it never should be. */
export async function scrollsSideways(page: Page): Promise<boolean> {
  return page.evaluate(
    () =>
      document.documentElement.scrollWidth >
      document.documentElement.clientWidth,
  );
}

/** Saves an appearance before the page loads, as if the user had chosen it on an earlier visit. */
export async function saveAppearance(
  page: Page,
  appearance: { theme: Theme; accent: Accent },
) {
  await page.addInitScript(
    ([key, value]) =>
      window.localStorage.setItem(key as string, value as string),
    [storageKey, JSON.stringify(appearance)],
  );
}

export function appearanceDialog(page: Page): Locator {
  return page.getByRole('dialog', { name: 'Appearance' });
}

export async function openAppearance(page: Page) {
  await page.getByRole('button', { name: 'Appearance' }).click();
  await expect(appearanceDialog(page)).toBeVisible();
}

/** The name of the element that has focus: its label, or its text. */
export async function focusedName(page: Page): Promise<string> {
  return page.evaluate(() => {
    const element = document.activeElement;
    if (!element || element === document.body) return '(page)';
    const labelled =
      element instanceof HTMLInputElement
        ? element.labels?.[0]?.textContent
        : null;
    return (
      element.getAttribute('aria-label') ??
      labelled ??
      element.textContent ??
      ''
    )
      .replace(/\s+/g, ' ')
      .trim();
  });
}

/** Presses Tab (or Shift+Tab) and returns the names of the elements that receive focus. */
export async function tabThrough(
  page: Page,
  count: number,
  key: 'Tab' | 'Shift+Tab' = 'Tab',
): Promise<string[]> {
  const names: string[] = [];
  for (let i = 0; i < count; i += 1) {
    await page.keyboard.press(key);
    names.push(await focusedName(page));
  }
  return names;
}

/** The colour a design token currently resolves to, as the browser reports it. */
export async function tokenColour(page: Page, token: string): Promise<string> {
  return page.evaluate((name) => {
    const probe = document.createElement('div');
    probe.style.color = `var(${name})`;
    document.body.append(probe);
    const colour = getComputedStyle(probe).color;
    probe.remove();
    return colour;
  }, token);
}

interface AxeResult {
  violations: {
    id: string;
    help: string;
    nodes: { target: unknown[] }[];
  }[];
}

/**
 * Runs axe-core in the page and returns one readable line per violation. Unlike the component
 * tests, this includes colour contrast, because a real browser applies the CSS.
 */
export async function accessibilityViolations(page: Page): Promise<string[]> {
  await page.addScriptTag({ path: axeSource });
  const result = await page.evaluate(() =>
    (window as unknown as { axe: { run: () => Promise<AxeResult> } }).axe.run(),
  );
  return result.violations.map(
    (violation) =>
      `${violation.id}: ${violation.help} (${violation.nodes
        .map((node) => node.target.join(' '))
        .join(', ')})`,
  );
}
