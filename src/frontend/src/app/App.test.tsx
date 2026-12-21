import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useNavigate } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { healthyReport, jsonResponse } from '../test/responses';
import { App } from './App';

const greeting = /^Good (morning|afternoon|evening)$/;

function renderAt(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  );
}

describe('App', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockImplementation(() => Promise.resolve(jsonResponse(healthyReport))),
    );
  });

  it('renders the home page with its landmarks, greeting and the system status', async () => {
    renderAt('/');

    expect(screen.getByRole('banner')).toBeInTheDocument();
    expect(screen.getByRole('main')).toHaveAttribute('id', 'main');
    expect(
      screen.getByRole('navigation', { name: 'Primary' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(
      greeting,
    );
    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe('Home · NEXUS'));
  });

  it('renders a not-found page for an unknown route and links back home', async () => {
    const user = userEvent.setup();
    renderAt('/does-not-exist');

    expect(
      screen.getByRole('heading', { level: 1, name: 'Page not found' }),
    ).toBeInTheDocument();
    await waitFor(() => expect(document.title).toBe('Page not found · NEXUS'));

    await user.click(screen.getByRole('link', { name: 'Go to the home page' }));

    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(
      greeting,
    );
    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
  });

  it('moves focus to the main content after a client-side navigation, and not on the first render', async () => {
    const user = userEvent.setup();
    renderAt('/does-not-exist');
    expect(screen.getByRole('main')).not.toHaveFocus();

    await user.click(screen.getByRole('link', { name: 'Go to the home page' }));

    expect(screen.getByRole('main')).toHaveFocus();
    await screen.findByText('The NEXUS API is healthy.');
  });

  it('moves focus to the main content when navigating from the home page to the not-found page', async () => {
    const user = userEvent.setup();
    function GoToUnknownPage() {
      const navigate = useNavigate();
      return (
        <button type="button" onClick={() => navigate('/does-not-exist')}>
          Go to an unknown page
        </button>
      );
    }
    render(
      <MemoryRouter>
        <GoToUnknownPage />
        <App />
      </MemoryRouter>,
    );
    expect(screen.getByRole('main')).not.toHaveFocus();

    await user.click(
      screen.getByRole('button', { name: 'Go to an unknown page' }),
    );

    expect(screen.getByRole('main')).toHaveFocus();
    expect(
      screen.getByRole('heading', { level: 1, name: 'Page not found' }),
    ).toBeInTheDocument();
  });

  it('puts a skip link to the main content first in the tab order', async () => {
    const user = userEvent.setup();
    renderAt('/');

    await user.tab();

    const skipLink = screen.getByRole('link', { name: 'Skip to main content' });
    expect(skipLink).toHaveFocus();
    expect(skipLink).toHaveAttribute('href', '#main');
    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
  });
});
