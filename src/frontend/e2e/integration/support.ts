import { expect, type Page } from '@playwright/test';
import type { Accent, Theme } from '../support';

export const password = 'a long and memorable passphrase';

/** An address that no earlier run used, so the journeys need no clean-up of the database. */
export function uniqueEmail(label: string): string {
  return `${label}-${Date.now()}-${Math.random().toString(36).slice(2, 8)}@example.test`;
}

export async function register(page: Page, email: string, secret = password) {
  await page.goto('/register');
  await expect(
    page.getByRole('heading', { level: 1, name: 'Create an account' }),
  ).toBeVisible();
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password', { exact: false }).fill(secret);
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(
    page.getByRole('button', { name: 'Account', exact: true }),
  ).toBeVisible();
}

export async function signIn(page: Page, email: string, secret = password) {
  await page.goto('/sign-in');
  await expect(
    page.getByRole('heading', { level: 1, name: 'Sign in' }),
  ).toBeVisible();
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password', { exact: false }).fill(secret);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(
    page.getByRole('button', { name: 'Account', exact: true }),
  ).toBeVisible();
}

export async function signOut(page: Page) {
  await page.getByRole('button', { name: 'Account', exact: true }).click();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Sign in' }),
  ).toBeVisible();
}

const themeLabels: Record<Theme, string> = {
  system: 'Match my device',
  light: 'Light',
  dark: 'Dark',
};
const accentLabels: Record<Accent, string> = {
  blue: 'Blue',
  teal: 'Teal',
  violet: 'Violet',
  rose: 'Rose',
};

/** Chooses a theme and accent in the Appearance dialog, and waits until the server has them. */
export async function chooseAppearance(
  page: Page,
  theme: Theme,
  accent: Accent,
) {
  await page.getByRole('button', { name: 'Appearance' }).click();
  const saved = page.waitForResponse(
    (response) =>
      response.url().endsWith('/api/v1/me/preferences') &&
      response.request().method() === 'PUT' &&
      response.request().postDataJSON()?.theme === theme &&
      response.request().postDataJSON()?.accent === accent,
  );
  await page.getByRole('radio', { name: themeLabels[theme] }).check();
  await page.getByRole('radio', { name: accentLabels[accent] }).check();
  await saved;
  await page.getByRole('button', { name: 'Done' }).click();
}

export async function expectAppearance(
  page: Page,
  theme: Theme,
  accent: Accent,
) {
  if (theme === 'system') {
    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
  } else {
    await expect(page.locator('html')).toHaveAttribute('data-theme', theme);
  }
  await expect(page.locator('html')).toHaveAttribute('data-accent', accent);
}

export interface SavedPreferences {
  theme: string;
  accent: string;
  isSaved: boolean;
  timeZoneId: string | null;
}

/** What the server holds for the signed-in user of this page, read through the page's own session. */
export async function serverPreferences(page: Page): Promise<SavedPreferences> {
  const response = await page.request.get('/api/v1/me/preferences');
  expect(response.status()).toBe(200);
  return (await response.json()) as SavedPreferences;
}
