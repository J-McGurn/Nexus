import { expect, test } from '@playwright/test';
import { focusedName, stubHealth, tabThrough } from './support';

test.describe('Keyboard navigation on a wide screen', () => {
  test('tabs through the header and every module', async ({ page }) => {
    await stubHealth(page, 'unavailable');
    await page.goto('/');
    await expect(page.getByRole('alert')).toBeVisible();

    const order = await tabThrough(page, 10);

    // The Menu button is hidden on wide screens.
    expect(order).toEqual([
      'Skip to main content',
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

  test('tabs back through the same order with Shift+Tab', async ({ page }) => {
    await stubHealth(page, 'unavailable');
    await page.goto('/');
    await expect(page.getByRole('alert')).toBeVisible();
    await tabThrough(page, 10);

    expect(await tabThrough(page, 9, 'Shift+Tab')).toEqual([
      'Calendar',
      'Projects',
      'Notes',
      'Tasks',
      'Home',
      'Account',
      'Appearance',
      'NEXUS',
      'Skip to main content',
    ]);
  });

  test('goes on from the navigation to the links of the dashboard cards', async ({
    page,
  }) => {
    await stubHealth(page, 'healthy');
    await page.goto('/');
    await expect(page.getByText('The NEXUS API is healthy.')).toBeVisible();

    const order = await tabThrough(page, 13);

    expect(order).toEqual([
      'Skip to main content',
      'NEXUS',
      'Appearance',
      'Account',
      'Home',
      'Tasks',
      'Notes',
      'Projects',
      'Calendar',
      'Open Tasks',
      'Open Notes',
      'Open Projects',
      'Open Calendar',
    ]);
  });

  test('shows the skip link when it has focus, and it moves focus to the main content', async ({
    page,
  }) => {
    await stubHealth(page, 'unavailable');
    await page.goto('/');
    await expect(page.getByRole('alert')).toBeVisible();
    const skipLink = page.getByRole('link', { name: 'Skip to main content' });
    expect(await skipLink.boundingBox()).toMatchObject({
      y: expect.any(Number),
    });
    expect((await skipLink.boundingBox())?.y).toBeLessThan(0);

    await page.keyboard.press('Tab');
    expect((await skipLink.boundingBox())?.y).toBeGreaterThanOrEqual(0);
    await page.keyboard.press('Enter');

    await expect(page.getByRole('main')).toBeFocused();
    await expect(page).toHaveURL(/#main$/);
    // The next Tab continues from the main content, not from the top of the page.
    expect(await tabThrough(page, 1)).toEqual(['Try again']);
  });

  test('shows a visible focus ring on every kind of control', async ({
    page,
  }) => {
    await stubHealth(page, 'unavailable');
    await page.goto('/');
    await expect(page.getByRole('alert')).toBeVisible();

    for (let i = 0; i < 8; i += 1) {
      await page.keyboard.press('Tab');
      const outline = await page.evaluate(() => {
        const style = getComputedStyle(document.activeElement as Element);
        return { style: style.outlineStyle, width: style.outlineWidth };
      });
      expect(outline, `focus stop ${i + 1}`).toEqual({
        style: 'solid',
        width: '3px',
      });
    }
  });

  test('marks the current page in the navigation', async ({ page }) => {
    await stubHealth(page);
    await page.goto('/');
    await expect(
      page.getByRole('link', { name: 'Home', exact: true }),
    ).toHaveAttribute('aria-current', 'page');

    await page.goto('/does-not-exist');
    await expect(
      page.getByRole('link', { name: 'Home', exact: true }),
    ).not.toHaveAttribute('aria-current');
  });
});

test.describe('Focus after navigation', () => {
  test('does not move focus on the first load', async ({ page }) => {
    await stubHealth(page);
    await page.goto('/does-not-exist');

    expect(await focusedName(page)).toBe('(page)');
  });

  test('moves focus to the main content after a client-side navigation', async ({
    page,
  }) => {
    await stubHealth(page);
    await page.goto('/does-not-exist');

    await page.getByRole('link', { name: 'Go to the home page' }).click();

    await expect(page.getByRole('heading', { level: 1 })).toContainText('Good');
    await expect(page.getByRole('main')).toBeFocused();
    await expect(page).toHaveTitle('Home · NEXUS');
  });

  test('also moves focus when the link is followed with the keyboard', async ({
    page,
  }) => {
    await stubHealth(page);
    await page.goto('/does-not-exist');
    await page.getByRole('link', { name: 'Go to the home page' }).focus();

    await page.keyboard.press('Enter');

    await expect(page.getByRole('main')).toBeFocused();
  });

  test('moves focus after browser back and forward', async ({ page }) => {
    await stubHealth(page);
    await page.goto('/');
    await page.getByRole('link', { name: 'Home', exact: true }).focus();
    await page.evaluate(() => {
      window.history.pushState({}, '', '/does-not-exist');
      window.dispatchEvent(new PopStateEvent('popstate'));
    });
    await expect(
      page.getByRole('heading', { name: 'Page not found' }),
    ).toBeVisible();
    await expect(page.getByRole('main')).toBeFocused();

    await page.goBack();

    await expect(page.getByRole('heading', { level: 1 })).toContainText('Good');
    await expect(page.getByRole('main')).toBeFocused();
  });
});
