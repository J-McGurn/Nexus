import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it } from 'vitest';
import { expectNoAccessibilityViolations } from '../test/axe';
import { defaultAccount, stubApi } from '../test/fakeApi';
import { App } from './App';

async function renderAt(path: string) {
  const result = render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  );
  // The shell is shown once the session has been checked.
  await screen.findByRole('main');
  return result;
}

describe('accessibility audit', () => {
  beforeEach(() => {
    stubApi({ signedInAs: defaultAccount });
  });

  it('finds no violations on the home page while the system status is loading', async () => {
    stubApi({ signedInAs: defaultAccount, health: 'pending' });
    await renderAt('/');
    expect(screen.getByRole('status')).toBeInTheDocument();

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the home page with the system status loaded', async () => {
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the home page when the system status fails', async () => {
    stubApi({ signedInAs: defaultAccount, health: 'unavailable' });
    await renderAt('/');
    await screen.findByRole('alert');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the not-found page', async () => {
    await renderAt('/does-not-exist');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations with the narrow-screen menu open', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');

    await user.click(screen.getByRole('button', { name: 'Menu' }));
    expect(screen.getByRole('button', { name: 'Menu' })).toHaveAttribute(
      'aria-expanded',
      'true',
    );

    await expectNoAccessibilityViolations();
  });

  it('finds no violations with the appearance dialog open', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    expect(screen.getByRole('dialog', { name: 'Appearance' })).toBeVisible();

    await expectNoAccessibilityViolations();
  });
});
