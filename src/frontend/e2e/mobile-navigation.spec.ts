import { expect, test } from '@playwright/test';
import {
  appearanceDialog,
  focusedName,
  openAppearance,
  stubHealth,
  tabThrough,
} from './support';

test.describe('Navigation on a narrow screen', () => {
  test.use({ viewport: { width: 375, height: 812 } });

  test.beforeEach(async ({ page }) => {
    await stubHealth(page, 'unavailable');
    await page.goto('/');
    await expect(page.getByRole('alert')).toBeVisible();
  });

  const menuButton = (page: import('@playwright/test').Page) =>
    page.getByRole('button', { name: 'Menu', exact: true });
  const navigation = (page: import('@playwright/test').Page) =>
    page.getByRole('navigation', { name: 'Primary' });

  test('hides the navigation behind a Menu button, and does not scroll sideways', async ({
    page,
  }) => {
    await expect(menuButton(page)).toBeVisible();
    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false');
    await expect(navigation(page)).toBeHidden();

    expect(
      await page.evaluate(
        () =>
          document.documentElement.scrollWidth <=
          document.documentElement.clientWidth,
      ),
    ).toBe(true);
  });

  test('opens the navigation over the content with every module listed', async ({
    page,
  }) => {
    await menuButton(page).click();

    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'true');
    await expect(navigation(page)).toBeVisible();
    await expect(
      navigation(page).getByRole('link', { name: 'Home' }),
    ).toBeVisible();
    for (const name of ['Tasks', 'Notes', 'Projects', 'Calendar']) {
      await expect(
        navigation(page).getByRole('listitem').filter({ hasText: name }),
      ).toBeVisible();
    }
    await expect(
      page.getByRole('button', { name: 'Close menu' }),
    ).toBeAttached();
    const box = await navigation(page).boundingBox();
    expect(box?.width).toBeLessThanOrEqual(375 * 0.85 + 1);
  });

  test('toggles closed from the same button', async ({ page }) => {
    await menuButton(page).click();
    await menuButton(page).click();

    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false');
    await expect(navigation(page)).toBeHidden();
  });

  test('closes on Escape and returns focus to the Menu button', async ({
    page,
  }) => {
    await menuButton(page).focus();
    await page.keyboard.press('Enter');
    await expect(navigation(page)).toBeVisible();

    await page.keyboard.press('Escape');

    await expect(navigation(page)).toBeHidden();
    expect(await focusedName(page)).toBe('Menu');
  });

  test('closes when the backdrop is clicked', async ({ page }) => {
    await menuButton(page).click();

    await page.mouse.click(360, 500);

    await expect(navigation(page)).toBeHidden();
    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false');
  });

  test('closes when a link is followed, and moves focus to the main content', async ({
    page,
  }) => {
    await page.goto('/does-not-exist');
    await menuButton(page).click();

    await navigation(page).getByRole('link', { name: 'Home' }).click();

    await expect(navigation(page)).toBeHidden();
    await expect(page.getByRole('main')).toBeFocused();
  });

  test('closes when the brand link is followed', async ({ page }) => {
    await menuButton(page).click();

    await page.getByRole('link', { name: 'NEXUS' }).click();

    await expect(navigation(page)).toBeHidden();
  });

  test('closes on browser back, and does not reopen', async ({ page }) => {
    await page.goto('/does-not-exist');
    await page.goBack();
    await menuButton(page).click();
    await expect(navigation(page)).toBeVisible();

    await page.goForward();

    await expect(
      page.getByRole('heading', { name: 'Page not found' }),
    ).toBeVisible();
    await expect(navigation(page)).toBeHidden();
    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false');
  });

  test('has a tab order of Menu, brand, Appearance, Account, then the navigation', async ({
    page,
  }) => {
    await menuButton(page).click();
    await menuButton(page).focus();

    expect(await tabThrough(page, 9)).toEqual([
      'NEXUS',
      'Appearance',
      'Account',
      'Home',
      'Tasks',
      'Notes',
      'Projects',
      'Calendar',
      'Try again',
    ]);
  });

  test('closes rather than letting focus move into the content behind it', async ({
    page,
  }) => {
    await menuButton(page).click();
    // The last link of the menu, so that the next stop is in the content.
    await navigation(page).getByRole('link', { name: 'Calendar' }).focus();

    await page.keyboard.press('Tab');

    expect(await focusedName(page)).toBe('Try again');
    await expect(navigation(page)).toBeHidden();
    await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false');
  });

  test('shows the sidebar and hides the Menu button when the screen widens', async ({
    page,
  }) => {
    await menuButton(page).click();

    await page.setViewportSize({ width: 1024, height: 768 });

    await expect(menuButton(page)).toBeHidden();
    await expect(navigation(page)).toBeVisible();
  });

  test('fits the Appearance dialog inside the screen', async ({ page }) => {
    await openAppearance(page);

    const box = await appearanceDialog(page).boundingBox();
    expect(box?.x).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(375);
    expect((box?.y ?? 0) + (box?.height ?? 0)).toBeLessThanOrEqual(812);
    await page.keyboard.press('Escape');
    await expect(appearanceDialog(page)).toBeHidden();
  });
});

test.describe('Navigation on a wide screen', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('always shows the sidebar and no Menu button', async ({ page }) => {
    await stubHealth(page);
    await page.goto('/');

    await expect(
      page.getByRole('button', { name: 'Menu', exact: true }),
    ).toBeHidden();
    await expect(
      page.getByRole('navigation', { name: 'Primary' }),
    ).toBeVisible();
  });
});
