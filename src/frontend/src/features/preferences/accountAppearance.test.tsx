import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import {
  accountStorageKey,
  readAppearance,
  storageKey,
} from '../../shared/appearance/appearance';
import {
  defaultAccount,
  otherAccount,
  stubApi,
  type FakeAccount,
} from '../../test/fakeApi';
import { renderApp } from '../../test/renderApp';
import { parsePreferences } from './accountAppearance';

const root = document.documentElement;
const theme = () => root.getAttribute('data-theme');
const accent = () => root.getAttribute('data-accent');

const dark = (account: FakeAccount, accentName = 'rose'): FakeAccount => ({
  ...account,
  preferences: { theme: 'dark', accent: accentName },
});

async function choose(
  user: ReturnType<typeof userEvent.setup>,
  themeName: string,
  accentName: string,
) {
  await user.click(screen.getByRole('button', { name: 'Appearance' }));
  await user.click(screen.getByRole('radio', { name: themeName }));
  await user.click(screen.getByRole('radio', { name: accentName }));
  await user.click(screen.getByRole('button', { name: 'Done' }));
}

const saves = (api: ReturnType<typeof stubApi>) =>
  api.to('/api/v1/me/preferences', 'PUT').map((request) => request.body);

describe('appearance for an anonymous visitor', () => {
  it('keeps the original behaviour: applied at once, saved on this device, and no account requests', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    expect(
      screen.getByText(/saved in this browser, on this device/),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: 'Dark' }));
    await user.click(screen.getByRole('radio', { name: 'Teal' }));

    expect(theme()).toBe('dark');
    expect(accent()).toBe('teal');
    expect(readAppearance(window.localStorage)).toEqual({
      theme: 'dark',
      accent: 'teal',
    });
    expect(window.localStorage.getItem(accountStorageKey)).toBeNull();
    expect(api.to('/api/v1/me/preferences')).toHaveLength(0);
  });

  it('paints the device appearance from storage', async () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'violet' }),
    );
    stubApi();
    renderApp('/sign-in');

    await screen.findByRole('heading', { name: 'Sign in' });
    expect(theme()).toBe('light');
    expect(accent()).toBe('violet');
  });
});

describe('appearance for a signed-in user', () => {
  it("applies the account's saved preferences, which win over the device", async () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'teal' }),
    );
    const api = stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');

    await waitFor(() => expect(theme()).toBe('dark'));
    expect(accent()).toBe('rose');
    expect(api.to('/api/v1/me/preferences', 'GET')).toHaveLength(1);
    expect(saves(api)).toEqual([]);
    // The device's own choice is not overwritten by the account's.
    expect(readAppearance(window.localStorage)).toEqual({
      theme: 'light',
      accent: 'teal',
    });
  });

  it("adopts the device's preferences and saves them to an account that has none", async () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'violet' }),
    );
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/');

    await waitFor(() =>
      expect(saves(api)).toEqual([{ theme: 'light', accent: 'violet' }]),
    );
    expect(theme()).toBe('light');
    expect(accent()).toBe('violet');
    expect(api.current?.preferences).toEqual({
      theme: 'light',
      accent: 'violet',
    });
  });

  it('saves a change to the account and says where it is kept', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');
    await waitFor(() => expect(theme()).toBe('dark'));

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    expect(screen.getByText(/saved to your account/)).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: 'Light' }));

    await waitFor(() =>
      expect(saves(api)).toEqual([{ theme: 'light', accent: 'rose' }]),
    );
    expect(theme()).toBe('light');
    expect(api.current?.preferences).toEqual({
      theme: 'light',
      accent: 'rose',
    });
  });

  it('keeps only the newest of a quick series of changes in flight, and the last one wins', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');
    await waitFor(() => expect(theme()).toBe('dark'));
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementation(async (input, init) => {
      if (init?.method === 'PUT') await gate;
      return original(input, init);
    });

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Light' }));
    await user.click(screen.getByRole('radio', { name: 'Blue' }));
    await user.click(screen.getByRole('radio', { name: 'Teal' }));
    release();

    await waitFor(() =>
      expect(api.current?.preferences).toEqual({
        theme: 'light',
        accent: 'teal',
      }),
    );
    expect(saves(api).length).toBeLessThanOrEqual(2);
    expect(saves(api).at(-1)).toEqual({ theme: 'light', accent: 'teal' });
  });

  it('lets a change made while the preferences are loading win over what arrives', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: dark(defaultAccount) });
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementation(async (input, init) => {
      if (String(input) === '/api/v1/me/preferences' && !init?.method)
        await gate;
      return original(input, init);
    });
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: 'Appearance' }));

    await user.click(screen.getByRole('radio', { name: 'Light' }));
    release();

    // Only the theme was changed, so the account's own accent is kept and the default is not written over it.
    await waitFor(() =>
      expect(saves(api)).toEqual([{ theme: 'light', accent: 'rose' }]),
    );
    expect(theme()).toBe('light');
    expect(accent()).toBe('rose');
  });

  it('caches the appearance with the account it belongs to, so that a reload paints without a flash', async () => {
    const user = userEvent.setup();
    stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await screen.findByRole('button', { name: 'Appearance' });

    await choose(user, 'Dark', 'Violet');

    expect(JSON.parse(window.localStorage.getItem(accountStorageKey)!)).toEqual(
      {
        userId: defaultAccount.id,
        theme: 'dark',
        accent: 'violet',
      },
    );
    // The device appearance, which an anonymous visitor would see, is untouched.
    expect(window.localStorage.getItem(storageKey)).toBeNull();
  });

  it('paints the cached appearance of the last user at first, before the session is known', async () => {
    window.localStorage.setItem(
      accountStorageKey,
      JSON.stringify({
        userId: defaultAccount.id,
        theme: 'dark',
        accent: 'rose',
      }),
    );
    stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');

    // Painted in the first render, while the session is still being checked.
    expect(screen.getByRole('status')).toHaveTextContent(
      'Checking your session',
    );
    expect(theme()).toBe('dark');
    expect(accent()).toBe('rose');
  });
});

describe('failures', () => {
  it('keeps the appearance usable, and says so, when the account cannot be reached', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount, preferencesDown: true });
    renderApp('/');
    await screen.findByRole('button', { name: 'Appearance' });

    await choose(user, 'Dark', 'Rose');
    await user.click(screen.getByRole('button', { name: 'Appearance' }));

    expect(theme()).toBe('dark');
    expect(accent()).toBe('rose');
    expect(await screen.findByRole('alert')).toHaveTextContent(
      /could not be updated/,
    );
    // The dashboard is still there.
    expect(screen.getByRole('main')).toBeInTheDocument();
    expect(api.current?.preferences).toBeNull();
  });

  it('saves again on the next change once the account can be reached', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount, preferencesDown: true });
    renderApp('/');
    await screen.findByRole('button', { name: 'Appearance' });
    await choose(user, 'Dark', 'Rose');
    api.preferencesDown = false;

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Teal' }));

    await waitFor(() =>
      expect(api.current?.preferences).toEqual({
        theme: 'dark',
        accent: 'teal',
      }),
    );
    await waitFor(() =>
      expect(screen.queryByRole('alert')).not.toBeInTheDocument(),
    );
  });

  it('applies the cached appearance when the session cannot be checked at all', async () => {
    window.localStorage.setItem(
      accountStorageKey,
      JSON.stringify({
        userId: defaultAccount.id,
        theme: 'dark',
        accent: 'teal',
      }),
    );
    const api = stubApi({ signedInAs: defaultAccount });
    api.fetch.mockRejectedValue(new TypeError('Failed to fetch'));
    renderApp('/');

    await screen.findByText('Your account could not be loaded.');
    expect(theme()).toBe('dark');
    expect(accent()).toBe('teal');
    // Not knowing who is signed in does not discard the cache.
    expect(window.localStorage.getItem(accountStorageKey)).not.toBeNull();
  });

  it('ignores a malformed answer and keeps what is shown', async () => {
    expect(() =>
      parsePreferences({ theme: 'sepia', accent: 'blue', isSaved: true }),
    ).toThrow();
    expect(() => parsePreferences({ theme: 'dark', accent: 'blue' })).toThrow();
    expect(() => parsePreferences(null)).toThrow();
    expect(
      parsePreferences({ theme: 'dark', accent: 'blue', isSaved: false }),
    ).toEqual({
      appearance: { theme: 'dark', accent: 'blue' },
      isSaved: false,
    });
  });
});

describe('account switching and signing out', () => {
  async function signOut(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Account' }));
    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    await screen.findByRole('heading', { name: 'Sign in' });
  }

  async function signIn(
    user: ReturnType<typeof userEvent.setup>,
    account: FakeAccount,
  ) {
    await user.type(screen.getByLabelText(/Email address/), account.email);
    await user.type(screen.getByLabelText(/^Password/), account.password);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await screen.findByRole('button', { name: 'Account' });
  }

  it("never shows one user's preferences to the next user, and each account loads its own", async () => {
    const user = userEvent.setup();
    const api = stubApi({
      signedInAs: dark(defaultAccount, 'violet'),
      accounts: [
        { ...otherAccount, preferences: { theme: 'light', accent: 'teal' } },
      ],
    });
    renderApp('/');
    await waitFor(() => expect(accent()).toBe('violet'));
    expect(theme()).toBe('dark');

    await signOut(user);
    // Back to the device: nothing of the previous user's remains, in the page or in storage.
    expect(theme()).toBeNull();
    expect(accent()).toBe('blue');
    expect(window.localStorage.getItem(accountStorageKey)).toBeNull();
    expect(JSON.stringify({ ...window.localStorage })).not.toContain('violet');

    await signIn(user, otherAccount);
    await waitFor(() => expect(accent()).toBe('teal'));
    expect(theme()).toBe('light');

    await signOut(user);
    await signIn(user, defaultAccount);
    await waitFor(() => expect(accent()).toBe('violet'));
    expect(theme()).toBe('dark');
    // Neither account's saved choice was changed by the other signing in.
    expect(api.accounts.get(otherAccount.email)?.preferences).toEqual({
      theme: 'light',
      accent: 'teal',
    });
    expect(api.accounts.get(defaultAccount.email)?.preferences).toEqual({
      theme: 'dark',
      accent: 'violet',
    });
  });

  it("does not give a new account the previous account's preferences as its starting point", async () => {
    const user = userEvent.setup();
    const api = stubApi({
      signedInAs: dark(defaultAccount, 'violet'),
      accounts: [{ ...otherAccount, preferences: null }],
    });
    renderApp('/');
    await waitFor(() => expect(accent()).toBe('violet'));
    await signOut(user);

    await signIn(user, otherAccount);

    // The second account had none, so it adopts the device's, which is the default. It must not adopt the first account's.
    await waitFor(() =>
      expect(saves(api)).toEqual([{ theme: 'system', accent: 'blue' }]),
    );
    expect(api.accounts.get(otherAccount.email)?.preferences).toEqual({
      theme: 'system',
      accent: 'blue',
    });
    expect(accent()).toBe('blue');
  });

  it("keeps the anonymous device's own choice through signing in and out", async () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'teal' }),
    );
    const user = userEvent.setup();
    stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');
    await waitFor(() => expect(theme()).toBe('dark'));

    await signOut(user);

    expect(theme()).toBe('light');
    expect(accent()).toBe('teal');
  });

  it('applies the device appearance when the session has ended', async () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'teal' }),
    );
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: dark(defaultAccount) });
    renderApp('/');
    await waitFor(() => expect(theme()).toBe('dark'));
    vi.spyOn(console, 'error').mockImplementation(() => {});

    api.expireSession();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Violet' }));

    await screen.findByRole('heading', { name: 'Sign in' });
    expect(theme()).toBe('light');
    expect(accent()).toBe('teal');
    expect(window.localStorage.getItem(accountStorageKey)).toBeNull();
  });
});
