import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { defaultAccount, otherAccount, stubApi } from '../../test/fakeApi';
import { renderApp } from '../../test/renderApp';
import { passwordMaxLength } from './passwordPolicy';

const location = () => screen.getByTestId('location').textContent;
const longEnough = 'a passphrase that is long enough';

async function signInAs(
  user: ReturnType<typeof userEvent.setup>,
  email: string,
  password: string,
) {
  await user.type(screen.getByLabelText(/Email address/), email);
  await user.type(screen.getByLabelText(/^Password/), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('the authentication state', () => {
  it('shows a loading state while the session is checked, then the dashboard for a signed-in user', async () => {
    stubApi({ signedInAs: defaultAccount });
    renderApp('/');

    expect(screen.getByRole('status')).toHaveTextContent(
      'Checking your session',
    );
    expect(await screen.findByRole('main')).toBeInTheDocument();
    expect(location()).toBe('/');
  });

  it('sends an anonymous visitor to sign in, and remembers the page they asked for', async () => {
    stubApi();
    renderApp('/some/page?x=1');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sign in' }),
    ).toBeInTheDocument();
    expect(location()).toBe('/sign-in?returnTo=%2Fsome%2Fpage%3Fx%3D1');
    expect(document.title).toBe('Sign in · NEXUS');
  });

  it('shows an error with a retry when the session cannot be checked, and recovers', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    api.fetch.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    renderApp('/');

    expect(
      await screen.findByText('Your account could not be loaded.'),
    ).toBeInTheDocument();
    expect(
      screen.getByText('The NEXUS API could not be reached.'),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('main')).toBeInTheDocument();
  });

  it('stores nothing about the session in browser storage', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, defaultAccount.email, defaultAccount.password);
    await screen.findByRole('main');

    const stored = JSON.stringify({
      ...window.localStorage,
      ...window.sessionStorage,
    });
    // The appearance cache is tagged with the opaque account identifier, so that another account never starts
    // from it. Nothing else about the account or the session is stored.
    expect(Object.keys(window.sessionStorage)).toEqual([]);
    expect(Object.keys(window.localStorage).sort()).toEqual([
      'nexus.appearance.account',
    ]);
    expect(stored).not.toContain(defaultAccount.email);
    expect(stored).not.toContain(defaultAccount.password);
    expect(stored).not.toMatch(/token/i);
    expect(document.cookie).toBe('');
  });
});

describe('signing in', () => {
  it('signs in with Enter, then goes to the page that was asked for', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/missing-page');
    await screen.findByRole('heading', { name: 'Sign in' });

    await user.type(
      screen.getByLabelText(/Email address/),
      defaultAccount.email,
    );
    await user.type(
      screen.getByLabelText(/^Password/),
      `${defaultAccount.password}{Enter}`,
    );

    expect(
      await screen.findByRole('heading', { name: 'Page not found' }),
    ).toBeInTheDocument();
    expect(location()).toBe('/missing-page');
  });

  it('fetches a new antiforgery token after signing in', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, defaultAccount.email, defaultAccount.password);
    await screen.findByRole('main');
    // Changing the appearance is the first unsafe request after signing in. It must carry a token for the new identity.
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Dark' }));

    // The first save adopts this device's appearance for the new account, and the second is the change just made.
    await waitFor(() =>
      expect(api.to('/api/v1/me/preferences', 'PUT')).toHaveLength(2),
    );
    const signInRequest = api.to('/api/v1/auth/sign-in')[0];
    expect(signInRequest?.token).toMatch(/^token:anonymous:/);
    for (const save of api.to('/api/v1/me/preferences', 'PUT')) {
      expect(save.token).toMatch(new RegExp(`^token:${defaultAccount.id}:`));
    }
  });

  it('ignores an unsafe address to return to', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/sign-in?returnTo=%2F%2Fevil.example');
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, defaultAccount.email, defaultAccount.password);

    await screen.findByRole('main');
    expect(location()).toBe('/');
  });

  it('shows one message for a wrong password, which does not say whether the account exists', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, defaultAccount.email, 'the wrong password');
    const wrongPassword = (await screen.findByRole('alert')).textContent;

    await user.clear(screen.getByLabelText(/Email address/));
    await user.type(
      screen.getByLabelText(/Email address/),
      'nobody@example.test',
    );
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    await waitFor(() =>
      expect(screen.getByRole('alert').textContent).toBe(wrongPassword),
    );
    expect(wrongPassword).toBe('The email address or password is not correct.');
    expect(location()).toBe('/sign-in');
  });

  it('asks for what is missing, links the message to the field and moves focus to it', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    const email = screen.getByLabelText(/Email address/);
    expect(email).toBeInvalid();
    expect(email).toHaveFocus();
    expect(email).toHaveAccessibleDescription('Enter your email address.');
    expect(screen.getByLabelText(/^Password/)).toHaveAccessibleDescription(
      'Enter your password.',
    );
    expect(api.to('/api/v1/auth/sign-in')).toHaveLength(0);
  });

  it('has no maxlength on the password, reports an over-long one and never alters it', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });
    const password = screen.getByLabelText(/^Password/);
    const tooLong = 'x'.repeat(passwordMaxLength + 1);

    expect(password).not.toHaveAttribute('maxlength');
    await user.type(
      screen.getByLabelText(/Email address/),
      defaultAccount.email,
    );
    await user.click(password);
    await user.paste(tooLong);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(password).toHaveValue(tooLong);
    expect(password).toHaveAccessibleDescription(
      `The password must be at most ${passwordMaxLength} characters.`,
    );
    expect(api.to('/api/v1/auth/sign-in')).toHaveLength(0);
  });

  it('sends the password exactly as typed, including spaces at both ends', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, defaultAccount.email, '  spaced password  ');

    await waitFor(() => expect(api.to('/api/v1/auth/sign-in')).toHaveLength(1));
    expect(api.to('/api/v1/auth/sign-in')[0]?.body).toEqual({
      email: defaultAccount.email,
      password: '  spaced password  ',
    });
  });

  it('disables the button and says that it is working while the request runs', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementation(async (input, init) => {
      if (String(input) === '/api/v1/auth/sign-in') await gate;
      return original(input, init);
    });

    await signInAs(user, defaultAccount.email, defaultAccount.password);

    const button = screen.getByRole('button', { name: 'Signing in…' });
    expect(button).toBeDisabled();
    expect(
      screen.getByRole('button', { name: 'Signing in…' }).closest('form'),
    ).toHaveAttribute('aria-busy', 'true');
    release();
    await screen.findByRole('main');
  });

  it('says that NEXUS could not be reached, and lets the user try again', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementationOnce(async () => {
      throw new TypeError('Failed to fetch');
    });

    await signInAs(user, defaultAccount.email, defaultAccount.password);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'NEXUS could not be reached',
    );
    expect(screen.getByRole('button', { name: 'Sign in' })).toBeEnabled();
    api.fetch.mockImplementation(original);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('main')).toBeInTheDocument();
  });

  it('keeps a signed-in user away from the sign-in page', async () => {
    stubApi({ signedInAs: defaultAccount });
    renderApp('/sign-in');

    await waitFor(() => expect(location()).toBe('/'));
    expect(await screen.findByRole('heading', { level: 1 })).toHaveTextContent(
      /^Good /,
    );
  });

  it('links to registration, and keeps the page to return to', async () => {
    stubApi();
    renderApp('/sign-in?returnTo=%2Fprojects');

    const link = await screen.findByRole('link', { name: 'Create an account' });

    expect(link).toHaveAttribute('href', '/register?returnTo=%2Fprojects');
  });
});

describe('registering', () => {
  it('creates an account, signs in and shows the dashboard', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });

    await user.type(screen.getByLabelText(/Email address/), 'new@example.test');
    await user.type(screen.getByLabelText(/^Password/), longEnough);
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    expect(await screen.findByRole('main')).toBeInTheDocument();
    expect(api.current?.email).toBe('new@example.test');
    expect(location()).toBe('/');
    expect(document.title).toBe('Home · NEXUS');
  });

  it('checks the length of the password before sending anything, with no maxlength', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });
    const password = screen.getByLabelText(/^Password/);
    expect(password).not.toHaveAttribute('maxlength');
    await user.type(screen.getByLabelText(/Email address/), 'new@example.test');

    await user.type(password, 'too short');
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(password).toHaveAccessibleDescription(/at least 12 characters/);
    expect(password).toHaveFocus();

    await user.clear(password);
    await user.click(password);
    await user.paste('y'.repeat(passwordMaxLength + 1));
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(password).toHaveValue('y'.repeat(passwordMaxLength + 1));
    expect(password).toHaveAccessibleDescription(/at most 128 characters/);
    expect(api.to('/api/v1/auth/register')).toHaveLength(0);
  });

  it('accepts exactly the longest allowed password', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });

    await user.type(screen.getByLabelText(/Email address/), 'new@example.test');
    await user.click(screen.getByLabelText(/^Password/));
    await user.paste('z'.repeat(passwordMaxLength));
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    await screen.findByRole('main');
    expect(api.to('/api/v1/auth/register')[0]?.body).toMatchObject({
      password: 'z'.repeat(128),
    });
  });

  it('says on the email field that the address is already registered', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });

    await user.type(screen.getByLabelText(/Email address/), otherAccount.email);
    await user.type(screen.getByLabelText(/^Password/), longEnough);
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    const email = screen.getByLabelText(/Email address/);
    await waitFor(() =>
      expect(email).toHaveAccessibleDescription(
        'An account with this email address already exists.',
      ),
    );
    expect(email).toHaveFocus();
  });

  it('says that registration is not available when the server does not offer it', async () => {
    const user = userEvent.setup();
    stubApi({ registrationEnabled: false });
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });

    await user.type(screen.getByLabelText(/Email address/), 'new@example.test');
    await user.type(screen.getByLabelText(/^Password/), longEnough);
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Registration is not available.',
    );
  });

  it('shows the server problem when the server rejects the password', async () => {
    const user = userEvent.setup();
    const api = stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });
    // The server counts differently from the page, so its answer must be shown too.
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementation(async (input, init) =>
      String(input) === '/api/v1/auth/register'
        ? new Response(
            JSON.stringify({ errors: { password: ['The server says no.'] } }),
            {
              status: 400,
              headers: { 'Content-Type': 'application/problem+json' },
            },
          )
        : original(input, init),
    );

    await user.type(screen.getByLabelText(/Email address/), 'new@example.test');
    await user.type(screen.getByLabelText(/^Password/), longEnough);
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    await waitFor(() =>
      expect(screen.getByLabelText(/^Password/)).toHaveAccessibleDescription(
        /The server says no\./,
      ),
    );
  });
});

describe('signing out and an ended session', () => {
  async function openAccount(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Account' }));
    return screen.getByRole('dialog', { name: 'Account' });
  }

  it('shows who is signed in in the account menu', async () => {
    const user = userEvent.setup();
    stubApi({ signedInAs: defaultAccount });
    renderApp('/');

    const dialog = await openAccount(user);

    expect(within(dialog).getByText(defaultAccount.email)).toBeInTheDocument();
  });

  it('signs out from the keyboard, ends the session and goes to the sign-in page without a page to return to', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/does-not-exist');
    const account = await screen.findByRole('button', { name: 'Account' });
    account.focus();

    await user.keyboard('{Enter}');
    await user.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(
      await screen.findByRole('heading', { name: 'Sign in' }),
    ).toBeInTheDocument();
    expect(location()).toBe('/sign-in');
    expect(api.current).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Account' }),
    ).not.toBeInTheDocument();
  });

  it('fetches a new antiforgery token after signing out', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: 'Account' }));
    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    await screen.findByRole('heading', { name: 'Sign in' });

    await signInAs(user, otherAccount.email, otherAccount.password);
    await screen.findByRole('main');

    const signOut = api.to('/api/v1/auth/sign-out')[0];
    const signIn = api.to('/api/v1/auth/sign-in')[0];
    expect(signOut?.token).toMatch(new RegExp(`^token:${defaultAccount.id}:`));
    expect(signIn?.token).toMatch(/^token:anonymous:/);
  });

  it('stays signed in and says so when signing out fails because NEXUS cannot be reached', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: 'Account' }));
    const original = api.fetch.getMockImplementation()!;
    api.fetch.mockImplementation(async (input, init) => {
      if (String(input) === '/api/v1/auth/sign-out')
        throw new TypeError('Failed to fetch');
      return original(input, init);
    });

    await user.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'you are still signed in',
    );
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeEnabled();
    expect(api.current).not.toBeNull();
  });

  it('sends the user to sign in, with a notice, when a request finds that the session has ended', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await screen.findByRole('main');

    api.expireSession();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Dark' }));

    expect(
      await screen.findByRole('heading', { name: 'Sign in' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent(
      'Your session has ended',
    );
    expect(location()).toBe('/sign-in');
  });

  it('returns to the page the user was on after signing in again', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/some-page');
    await screen.findByRole('heading', { name: 'Page not found' });

    api.expireSession();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Dark' }));
    await screen.findByRole('heading', { name: 'Sign in' });
    expect(location()).toBe('/sign-in?returnTo=%2Fsome-page');

    await signInAs(user, defaultAccount.email, defaultAccount.password);

    expect(
      await screen.findByRole('heading', { name: 'Page not found' }),
    ).toBeInTheDocument();
    expect(location()).toBe('/some-page');
  });
});
