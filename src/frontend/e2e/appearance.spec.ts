import { expect, test } from '@playwright/test';
import {
  accountStorageKey,
  stubbedUser,
  accentColour,
  accents,
  appearanceDialog,
  background,
  focusedName,
  openAppearance,
  saveAppearance,
  stubHealth,
  storageKey,
  tabThrough,
  tokenColour,
} from './support';

test.beforeEach(async ({ page }) => {
  await stubHealth(page);
});

test.describe('Appearance dialog', () => {
  test('opens from the header button and names itself', async ({ page }) => {
    await page.goto('/');
    await expect(appearanceDialog(page)).toBeHidden();

    await openAppearance(page);

    await expect(
      appearanceDialog(page).getByRole('heading', { name: 'Appearance' }),
    ).toBeVisible();
    await expect(
      appearanceDialog(page).getByRole('group', { name: 'Theme' }),
    ).toBeVisible();
    await expect(
      appearanceDialog(page).getByRole('group', { name: 'Accent colour' }),
    ).toBeVisible();
  });

  test('moves focus into the dialog when it opens', async ({ page }) => {
    await page.goto('/');
    await openAppearance(page);

    expect(
      await page.evaluate(() =>
        document.querySelector('dialog')?.contains(document.activeElement),
      ),
    ).toBe(true);
  });

  test('keeps keyboard focus inside the dialog, forwards and backwards', async ({
    page,
  }) => {
    await page.goto('/');
    await openAppearance(page);
    // A native modal dialog does not wrap focus. After its last control, focus passes to the
    // browser's own interface, so the active element is the page body. Focus never reaches an
    // element of the page behind the dialog, and the next Tab enters the dialog again.
    const place = () =>
      page.evaluate(() => {
        const active = document.activeElement;
        if (active === document.body || active === null) return 'browser';
        return document.querySelector('dialog')?.contains(active)
          ? 'dialog'
          : 'page behind';
      });

    const forwards: string[] = [];
    for (let i = 0; i < 12; i += 1) {
      await page.keyboard.press('Tab');
      expect(await place(), `after Tab ${i + 1}`).not.toBe('page behind');
      forwards.push(await focusedName(page));
    }
    // Every control in the dialog is reachable: the close button, one stop per radio group, and Done.
    expect(new Set(forwards)).toEqual(
      new Set(['Close', 'Match my device', 'Blue', 'Done', '(page)']),
    );
    // The cycle repeats, so focus comes back into the dialog and does not get lost.
    expect(forwards.slice(0, 5)).toEqual(forwards.slice(5, 10));

    for (let i = 0; i < 12; i += 1) {
      await page.keyboard.press('Shift+Tab');
      expect(await place(), `after Shift+Tab ${i + 1}`).not.toBe('page behind');
    }
  });

  test('makes the page behind it inert', async ({ page }) => {
    await page.goto('/');
    await openAppearance(page);

    const behind = await page.evaluate(() => {
      const home = document.querySelector<HTMLElement>('a[href="/"].nav-item');
      home?.focus();
      return document.activeElement === home;
    });

    expect(behind).toBe(false);
  });

  test('closes on Escape and returns focus to the button that opened it', async ({
    page,
  }) => {
    await page.goto('/');
    await openAppearance(page);

    await page.keyboard.press('Escape');

    await expect(appearanceDialog(page)).toBeHidden();
    expect(await focusedName(page)).toBe('Appearance');
  });

  test('closes from the Close button, the Done button and a click on the backdrop', async ({
    page,
  }) => {
    await page.goto('/');

    await openAppearance(page);
    await appearanceDialog(page).getByRole('button', { name: 'Close' }).click();
    await expect(appearanceDialog(page)).toBeHidden();
    expect(await focusedName(page)).toBe('Appearance');

    await openAppearance(page);
    await appearanceDialog(page).getByRole('button', { name: 'Done' }).click();
    await expect(appearanceDialog(page)).toBeHidden();
    expect(await focusedName(page)).toBe('Appearance');

    await openAppearance(page);
    await page.mouse.click(5, 5);
    await expect(appearanceDialog(page)).toBeHidden();
  });

  test('stays open when its own content is clicked', async ({ page }) => {
    await page.goto('/');
    await openAppearance(page);

    await appearanceDialog(page).getByRole('heading').click();

    await expect(appearanceDialog(page)).toBeVisible();
  });

  test('can be opened and operated entirely from the keyboard', async ({
    page,
  }) => {
    await page.goto('/');
    await page.getByRole('button', { name: 'Appearance' }).focus();
    await page.keyboard.press('Enter');
    await expect(appearanceDialog(page)).toBeVisible();

    // Focus is on Close; the next stop is the selected theme radio. Arrow keys change the choice.
    await tabThrough(page, 1);
    expect(await focusedName(page)).toBe('Match my device');
    await page.keyboard.press('ArrowDown');
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
    await page.keyboard.press('ArrowDown');
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  });
});

test.describe('Theme and accent', () => {
  test('follows the operating system until a theme is chosen', async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto('/');
    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.dark,
    );

    await page.emulateMedia({ colorScheme: 'light' });
    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.light,
    );
  });

  test('applies Light and Dark over the operating system setting', async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto('/');
    await openAppearance(page);

    await page.getByRole('radio', { name: 'Light' }).check();
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.light,
    );

    await page.emulateMedia({ colorScheme: 'light' });
    await page.getByRole('radio', { name: 'Dark' }).check();
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.dark,
    );

    await page.getByRole('radio', { name: 'Match my device' }).check();
    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.light,
    );
  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`resolves every accent colour in the ${scheme} theme`, async ({
      page,
    }) => {
      await page.goto('/');
      await openAppearance(page);
      await page
        .getByRole('radio', { name: scheme === 'light' ? 'Light' : 'Dark' })
        .check();

      for (const accent of accents) {
        await page
          .getByRole('radio', {
            name: accent[0]?.toUpperCase() + accent.slice(1),
          })
          .check();
        await expect(page.locator('html')).toHaveAttribute(
          'data-accent',
          accent,
        );
        expect(await tokenColour(page, '--color-accent')).toBe(
          accentColour[scheme][accent],
        );
      }
    });
  }

  test('shows the accent on the primary button and the current navigation item', async ({
    page,
  }) => {
    await page.goto('/');
    await openAppearance(page);
    await page.getByRole('radio', { name: 'Light' }).check();
    await page.getByRole('radio', { name: 'Rose' }).check();

    await expect(page.getByRole('button', { name: 'Done' })).toHaveCSS(
      'background-color',
      accentColour.light.rose,
    );
    await expect(page.getByRole('link', { name: 'Home' })).not.toHaveCSS(
      'background-color',
      'rgba(0, 0, 0, 0)',
    );
  });
});

test.describe('Persistence', () => {
  test('keeps the theme and accent after a reload, and shows them selected', async ({
    page,
  }) => {
    await page.goto('/');
    await openAppearance(page);
    await page.getByRole('radio', { name: 'Dark' }).check();
    await page.getByRole('radio', { name: 'Violet' }).check();

    await page.reload();

    await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'violet');
    expect(await tokenColour(page, '--color-accent')).toBe(
      accentColour.dark.violet,
    );
    // Signed in, the choice is kept with the account and cached with the account's identifier. The device's own
    // choice, which an anonymous visitor would see, is not changed.
    expect(
      await page.evaluate(
        (key) => window.localStorage.getItem(key),
        accountStorageKey,
      ),
    ).toBe(
      JSON.stringify({
        userId: stubbedUser.id,
        theme: 'dark',
        accent: 'violet',
      }),
    );
    expect(
      await page.evaluate(
        (key) => window.localStorage.getItem(key),
        storageKey,
      ),
    ).toBeNull();

    await openAppearance(page);
    await expect(page.getByRole('radio', { name: 'Dark' })).toBeChecked();
    await expect(page.getByRole('radio', { name: 'Violet' })).toBeChecked();
  });

  test('applies a saved choice before the first paint, so the wrong colours never show', async ({
    page,
  }) => {
    await saveAppearance(page, { theme: 'dark', accent: 'teal' });
    await page.emulateMedia({ colorScheme: 'light' });

    await page.goto('/');

    await expect(page.locator('body')).toHaveCSS(
      'background-color',
      background.dark,
    );
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'teal');
  });

  test('keeps the choice when moving between pages', async ({ page }) => {
    await saveAppearance(page, { theme: 'light', accent: 'rose' });
    await page.goto('/');
    await page.goto('/does-not-exist');

    await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'rose');
  });

  test('falls back to the defaults when the saved value is damaged, and the page still works', async ({
    page,
  }) => {
    await page.addInitScript(
      (key) => window.localStorage.setItem(key, '{not json'),
      storageKey,
    );

    await page.goto('/');

    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'blue');
  });

  test('ignores unrecognised values in an otherwise valid saved choice', async ({
    page,
  }) => {
    await page.addInitScript(
      (key) =>
        window.localStorage.setItem(
          key,
          JSON.stringify({ theme: 'sepia', accent: 'rose' }),
        ),
      storageKey,
    );

    await page.goto('/');

    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'rose');
  });
});
