import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { expectNoAccessibilityViolations } from '../test/axe';
import {
  healthyReport,
  jsonResponse,
  unavailableProblem,
} from '../test/responses';
import { App } from './App';

function renderAt(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  );
}

describe('accessibility audit', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockImplementation(() => Promise.resolve(jsonResponse(healthyReport))),
    );
  });

  it('finds no violations on the home page while the system status is loading', async () => {
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(new Promise(() => {})));
    renderAt('/');
    expect(screen.getByRole('status')).toBeInTheDocument();

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the home page with the system status loaded', async () => {
    renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the home page when the system status fails', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockResolvedValue(
          jsonResponse(
            unavailableProblem,
            { status: 503 },
            'application/problem+json',
          ),
        ),
    );
    renderAt('/');
    await screen.findByRole('alert');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations on the not-found page', async () => {
    renderAt('/does-not-exist');

    await expectNoAccessibilityViolations();
  });

  it('finds no violations with the narrow-screen menu open', async () => {
    const user = userEvent.setup();
    renderAt('/');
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
    renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');

    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    expect(screen.getByRole('dialog', { name: 'Appearance' })).toBeVisible();

    await expectNoAccessibilityViolations();
  });
});
