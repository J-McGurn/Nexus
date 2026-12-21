import { expect, test, type Page } from '@playwright/test';
import {
  accentColour,
  accents,
  accessibilityViolations,
  openAppearance,
  saveAppearance,
  storageKey,
  tabThrough,
  tokenColour,
  type Theme,
} from './support';

/** An anonymous visitor: the session endpoint answers 401, as the real one does without a cookie. */
async function stubAnonymous(page: Page) {
  await page.route('**/api/v1/me', (route) =>
    route.fulfill({
      status: 401,
      contentType: 'application/problem+json',
      body: JSON.stringify({ title: 'Unauthorized', status: 401 }),
    }),
  );
}

test.beforeEach(async ({ page }) => {
  await stubAnonymous(page);
});

test.describe('Redirects', () => {
  test('sends an anonymous visitor to sign in and keeps the page they asked for', async ({
    page,
  }) => {
    await page.goto('/some/page?x=1');

    await expect(page).toHaveURL(/\/sign-in\?returnTo=%2Fsome%2Fpage%3Fx%3D1$/);
    await expect(
      page.getByRole('heading', { level: 1, name: 'Sign in' }),
    ).toBeVisible();
  });

  test('shows the registration page', async ({ page }) => {
    await page.goto('/register');

    await expect(
      page.getByRole('heading', { level: 1, name: 'Create an account' }),
    ).toBeVisible();
  });
});

test.describe('Appearance for an anonymous visitor', () => {
  test('is saved on this device and kept after a reload, as before accounts existed', async ({
    page,
  }) => {
    await page.goto('/sign-in');
    await openAppearance(page);
    await expect(
      page.getByText('saved in this browser, on this device'),
    ).toBeVisible();
    await page.getByRole('radio', { name: 'Dark' }).check();
    await page.getByRole('radio', { name: 'Teal' }).check();

    await page.reload();

    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'teal');
    expect(
      await page.evaluate(
        (key) => window.localStorage.getItem(key),
        storageKey,
      ),
    ).toBe(JSON.stringify({ theme: 'dark', accent: 'teal' }));
    expect(await tokenColour(page, '--color-accent')).toBe(
      accentColour.dark.teal,
    );
  });

  test('makes no request for account preferences', async ({ page }) => {
    const requests: string[] = [];
    page.on('request', (request) =>
      requests.push(new URL(request.url()).pathname),
    );

    await page.goto('/sign-in');
    await openAppearance(page);
    await page.getByRole('radio', { name: 'Light' }).check();

    expect(requests.filter((path) => path.includes('/preferences'))).toEqual(
      [],
    );
  });
});

test.describe('Keyboard', () => {
  test('tabs through the sign-in page in reading order, and Enter submits', async ({
    page,
  }) => {
    await page.route('**/api/v1/auth/antiforgery', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: '{"token":"t"}',
      }),
    );
    let attempts = 0;
    await page.route('**/api/v1/auth/sign-in', (route) => {
      attempts += 1;
      return route.fulfill({
        status: 401,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'Sign-in failed',
          status: 401,
          code: 'invalid_credentials',
        }),
      });
    });
    await page.goto('/sign-in');
    await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();

    expect(await tabThrough(page, 7)).toEqual([
      'Skip to main content',
      'NEXUS',
      'Appearance',
      'Email address (required)',
      'Password (required)',
      'Sign in',
      'Create an account',
    ]);

    await page.getByLabel('Email address').fill('someone@example.test');
    await page.getByLabel('Password').fill('not the right one');
    await page.getByLabel('Password').press('Enter');

    await expect(page.getByRole('alert')).toHaveText(
      'The email address or password is not correct.',
    );
    expect(attempts).toBe(1);
  });
});

const schemes: readonly Exclude<Theme, 'system'>[] = ['light', 'dark'];
for (const theme of schemes) {
  for (const accent of accents) {
    test(`the sign-in and registration pages pass an accessibility audit with colour contrast (${theme}, ${accent})`, async ({
      page,
    }) => {
      await saveAppearance(page, { theme, accent });

      await page.goto('/sign-in');
      await page.getByRole('button', { name: 'Sign in' }).click();
      await expect(page.getByText('Enter your email address.')).toBeVisible();
      expect(await accessibilityViolations(page)).toEqual([]);

      await page.getByRole('link', { name: 'Create an account' }).click();
      await page.getByRole('button', { name: 'Create account' }).click();
      await expect(page.getByText('Enter a password.')).toBeVisible();
      expect(await accessibilityViolations(page)).toEqual([]);
    });
  }
}
