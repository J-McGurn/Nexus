import { expect, test, type Page } from '@playwright/test';
import {
  accents,
  accessibilityViolations,
  openAppearance,
  saveAppearance,
  stubHealth,
  type Accent,
  type HealthMode,
  type Theme,
} from './support';

const schemes: readonly Exclude<Theme, 'system'>[] = ['light', 'dark'];

async function expectNoViolations(page: Page) {
  expect(await accessibilityViolations(page)).toEqual([]);
}

async function load(
  page: Page,
  path: string,
  options: { theme: Theme; accent: Accent; health: HealthMode },
) {
  await stubHealth(page, options.health);
  await saveAppearance(page, options);
  await page.goto(path);
}

// Each state is checked with axe-core in a real browser, so colour contrast is included.
for (const theme of schemes) {
  test.describe(`${theme} theme, default accent`, () => {
    const base = { theme, accent: 'blue' as const };

    test('home page with the system status loaded', async ({ page }) => {
      await load(page, '/', { ...base, health: 'healthy' });
      await expect(page.getByText('The NEXUS API is healthy.')).toBeVisible();
      await expectNoViolations(page);
    });

    test('home page with the system status loading', async ({ page }) => {
      await load(page, '/', { ...base, health: 'pending' });
      await expect(page.getByRole('status')).toBeVisible();
      await expectNoViolations(page);
    });

    test('home page with the system status failed', async ({ page }) => {
      await load(page, '/', { ...base, health: 'unavailable' });
      await expect(page.getByRole('alert')).toBeVisible();
      await expectNoViolations(page);
    });

    test('not-found page', async ({ page }) => {
      await load(page, '/does-not-exist', { ...base, health: 'healthy' });
      await expect(
        page.getByRole('heading', { name: 'Page not found' }),
      ).toBeVisible();
      await expectNoViolations(page);
    });

    test('Appearance dialog open', async ({ page }) => {
      await load(page, '/', { ...base, health: 'healthy' });
      await openAppearance(page);
      await expectNoViolations(page);
    });

    test('narrow screen with the menu open', async ({ page }) => {
      await page.setViewportSize({ width: 375, height: 812 });
      await load(page, '/', { ...base, health: 'unavailable' });
      await page.getByRole('button', { name: 'Menu' }).click();
      await expect(
        page.getByRole('navigation', { name: 'Primary' }),
      ).toBeVisible();
      await expectNoViolations(page);
    });

    test('narrow screen with the Appearance dialog open', async ({ page }) => {
      await page.setViewportSize({ width: 375, height: 812 });
      await load(page, '/', { ...base, health: 'healthy' });
      await openAppearance(page);
      await expectNoViolations(page);
    });
  });
}

// The accent changes link, button, focus and navigation colours, so each preset is checked in both themes.
for (const theme of schemes) {
  for (const accent of accents) {
    test(`home page and dialog, ${theme} theme, ${accent} accent`, async ({
      page,
    }) => {
      await load(page, '/', { theme, accent, health: 'unavailable' });
      await expect(page.getByRole('alert')).toBeVisible();
      await expectNoViolations(page);

      await openAppearance(page);
      await expectNoViolations(page);
    });
  }
}
