import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { defaultAccount, stubApi } from '../../test/fakeApi';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { renderApp } from '../../test/renderApp';

describe('accessibility audit of the authentication pages', () => {
  it('finds no violations on the sign-in page', async () => {
    stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the sign-in page with field errors', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/sign-in');
    await user.click(await screen.findByRole('button', { name: 'Sign in' }));

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the sign-in page with a form error and an ended-session notice', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await screen.findByRole('main');
    api.expireSession();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Violet' }));
    await screen.findByRole('heading', { name: 'Sign in' });
    await user.type(
      screen.getByLabelText(/Email address/),
      'someone@example.test',
    );
    await user.type(screen.getByLabelText(/^Password/), 'the wrong password');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await screen.findByRole('alert');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the registration page, with and without errors', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/register');
    await screen.findByRole('heading', { name: 'Create an account' });
    await expectNoAccessibilityViolations();

    await user.click(screen.getByRole('button', { name: 'Create account' }));
    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the loading state and the session error state', async () => {
    stubApi({ signedInAs: defaultAccount }).fetch.mockRejectedValue(
      new TypeError('Failed to fetch'),
    );
    renderApp('/');
    expect(screen.getByRole('status')).toBeInTheDocument();
    await expectNoAccessibilityViolations();

    await screen.findByText('Your account could not be loaded.');
    await expectNoAccessibilityViolations();
  });

  it('finds no violations with the account dialog open', async () => {
    const user = userEvent.setup();
    stubApi({ signedInAs: defaultAccount });
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: 'Account' }));
    await screen.findByRole('dialog', { name: 'Account' });

    await expectNoAccessibilityViolations();
  });

  it('labels every field and lets the page be used with the keyboard alone', async () => {
    const user = userEvent.setup();
    stubApi();
    renderApp('/sign-in');
    await screen.findByRole('heading', { name: 'Sign in' });

    await user.tab(); // Skip link.
    await user.tab(); // Brand.
    await user.tab(); // Appearance.
    await user.tab();
    expect(screen.getByLabelText(/Email address/)).toHaveFocus();
    await user.tab();
    expect(screen.getByLabelText(/^Password/)).toHaveFocus();
    await user.tab();
    expect(screen.getByRole('button', { name: 'Sign in' })).toHaveFocus();
    await user.tab();
    expect(
      screen.getByRole('link', { name: 'Create an account' }),
    ).toHaveFocus();
  });
});
