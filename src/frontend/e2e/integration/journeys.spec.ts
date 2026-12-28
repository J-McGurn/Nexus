import { expect, test } from '@playwright/test';
import { accountStorageKey, storageKey } from '../support';
import {
  chooseAppearance,
  expectAppearance,
  password,
  register,
  serverPreferences,
  signIn,
  signOut,
  uniqueEmail,
} from './support';

// These tests use the real API and a real database. Nothing is stubbed.

test('Journey 1: a new account registers, changes its appearance, and keeps it after a reload', async ({
  page,
}) => {
  const email = uniqueEmail('journey1');

  await test.step('an anonymous visitor is asked to sign in', async () => {
    await page.goto('/');
    await expect(page).toHaveURL(/\/sign-in$/);
    await expect(
      page.getByRole('heading', { level: 1, name: 'Sign in' }),
    ).toBeVisible();
  });

  await test.step('registers and becomes authenticated', async () => {
    await page.getByRole('link', { name: 'Create an account' }).click();
    await expect(page).toHaveURL(/\/register$/);
    // The address changes before the page does, so wait for the new page before typing into it.
    await expect(
      page.getByRole('heading', { level: 1, name: 'Create an account' }),
    ).toBeVisible();
    await page.getByLabel('Email address').fill(email);
    await page.getByLabel('Password', { exact: false }).fill(password);
    await page.getByRole('button', { name: 'Create account' }).click();

    await expect(page).toHaveURL(/\/$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      /^Good (morning|afternoon|evening)$/,
    );
    await expect(
      page.getByRole('navigation', { name: 'Primary' }),
    ).toBeVisible();
    await expect(page.getByText('The NEXUS API is healthy.')).toBeVisible();
  });

  await test.step('changes the theme and accent', async () => {
    await chooseAppearance(page, 'dark', 'violet');
    await expectAppearance(page, 'dark', 'violet');
  });

  await test.step('the preferences are in the database, and survive a reload', async () => {
    expect(await serverPreferences(page)).toEqual({
      theme: 'dark',
      accent: 'violet',
      isSaved: true,
      timeZoneId: null,
    });
    await page.reload();
    await expect(
      page.getByRole('button', { name: 'Account', exact: true }),
    ).toBeVisible();
    await expectAppearance(page, 'dark', 'violet');
  });

  await test.step('the account is the authority: they come back with nothing in browser storage', async () => {
    await page.evaluate(() => window.localStorage.clear());
    await page.reload();
    await expect(
      page.getByRole('button', { name: 'Account', exact: true }),
    ).toBeVisible();
    await expectAppearance(page, 'dark', 'violet');
  });
});

test('Journey 2: an existing account signs out, signs back in, and gets its preferences back', async ({
  page,
  browser,
}) => {
  const email = uniqueEmail('journey2');
  await register(page, email);
  await chooseAppearance(page, 'light', 'rose');

  await test.step('shows who is signed in', async () => {
    await page.getByRole('button', { name: 'Account', exact: true }).click();
    await expect(
      page.getByRole('dialog', { name: 'Account', exact: true }),
    ).toContainText(email);
    await page.getByRole('button', { name: 'Close' }).click();
  });

  await test.step('signs out, and nothing of the account is left in the page or in browser storage', async () => {
    await signOut(page);
    await expect(page).toHaveURL(/\/sign-in$/);
    await expect(
      page.getByRole('button', { name: 'Account', exact: true }),
    ).toHaveCount(0);
    expect(
      await page.evaluate(
        (key) => window.localStorage.getItem(key),
        accountStorageKey,
      ),
    ).toBeNull();
    await expect(page.locator('html')).not.toHaveAttribute('data-theme');
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'blue');
    expect((await page.request.get('/api/v1/me')).status()).toBe(401);
  });

  await test.step('signs back in and gets the saved preferences, and the right account menu', async () => {
    await signIn(page, email);
    await expectAppearance(page, 'light', 'rose');
    await page.getByRole('button', { name: 'Account', exact: true }).click();
    await expect(
      page.getByRole('dialog', { name: 'Account', exact: true }),
    ).toContainText(`Signed in as ${email}`);
  });

  await test.step('another device (a fresh browser) gets the same preferences', async () => {
    const context = await browser.newContext({
      baseURL: 'http://localhost:4180',
    });
    const other = await context.newPage();
    await signIn(other, email);
    await expectAppearance(other, 'light', 'rose');
    await context.close();
  });
});

test('Journey 3: two users on one browser never see each other’s preferences', async ({
  page,
}) => {
  const userA = uniqueEmail('journey3a');
  const userB = uniqueEmail('journey3b');

  await test.step('user A saves distinctive preferences and signs out', async () => {
    await register(page, userA);
    await chooseAppearance(page, 'dark', 'teal');
    await signOut(page);
    const stored = await page.evaluate(() =>
      JSON.stringify({ ...window.localStorage }),
    );
    expect(stored).not.toContain('teal');
  });

  await test.step('user B registers and starts from the defaults, not from A', async () => {
    await register(page, userB);
    await expectAppearance(page, 'system', 'blue');
    // The page shows these values before the account has them, so wait for the save to arrive.
    await expect
      .poll(() => serverPreferences(page))
      .toEqual({
        theme: 'system',
        accent: 'blue',
        isSaved: true,
        timeZoneId: null,
      });
  });

  await test.step('user B saves different preferences and signs out', async () => {
    await chooseAppearance(page, 'light', 'rose');
    await signOut(page);
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'blue');
  });

  await test.step('user A signs back in, and their original preferences are intact', async () => {
    await signIn(page, userA);
    await expectAppearance(page, 'dark', 'teal');
    expect(await serverPreferences(page)).toEqual({
      theme: 'dark',
      accent: 'teal',
      isSaved: true,
      timeZoneId: null,
    });
  });

  await test.step('user B, signing in again, still has theirs', async () => {
    await signOut(page);
    await signIn(page, userB);
    await expectAppearance(page, 'light', 'rose');
  });
});

test('an anonymous visitor’s own choice stays on the device, and is adopted by an account that has none', async ({
  page,
}) => {
  await page.goto('/sign-in');
  await page.getByRole('button', { name: 'Appearance' }).click();
  await page.getByRole('radio', { name: 'Dark' }).check();
  await page.getByRole('radio', { name: 'Rose' }).check();
  expect(
    await page.evaluate((key) => window.localStorage.getItem(key), storageKey),
  ).toBe(JSON.stringify({ theme: 'dark', accent: 'rose' }));
  await page.getByRole('button', { name: 'Done' }).click();

  await register(page, uniqueEmail('adopt'));

  await expectAppearance(page, 'dark', 'rose');
  await expect
    .poll(async () => (await serverPreferences(page)).isSaved)
    .toBe(true);
  expect(await serverPreferences(page)).toMatchObject({
    theme: 'dark',
    accent: 'rose',
  });
});

test('registration reports an address that is already registered, and a wrong password gets one message', async ({
  page,
}) => {
  const email = uniqueEmail('errors');
  await register(page, email);
  await signOut(page);

  await page.goto('/register');
  await page.getByLabel('Email address').fill(email.toUpperCase());
  await page.getByLabel('Password', { exact: false }).fill(password);
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByLabel('Email address')).toHaveAccessibleDescription(
    'An account with this email address already exists.',
  );

  await page.goto('/sign-in');
  await page.getByLabel('Email address').fill(email);
  await page
    .getByLabel('Password', { exact: false })
    .fill('not the right password');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('alert')).toHaveText(
    'The email address or password is not correct.',
  );

  await page.getByLabel('Email address').fill(uniqueEmail('nobody'));
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('alert')).toHaveText(
    'The email address or password is not correct.',
  );
});
