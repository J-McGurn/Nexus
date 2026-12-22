import { render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { formatLongDate } from '../features/dashboard/greeting';
import { healthyReport, jsonResponse } from '../test/responses';
import { HomePage } from './HomePage';

function renderHome() {
  return render(
    <MemoryRouter>
      <HomePage />
    </MemoryRouter>,
  );
}

describe('HomePage', () => {
  beforeEach(() => {
    // Only the clock is faked, so timers used by Testing Library still run.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 20, 9, 30));
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockImplementation(() => Promise.resolve(jsonResponse(healthyReport))),
    );
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('greets the user for the time of day and shows today’s date', async () => {
    renderHome();

    expect(
      screen.getByRole('heading', { level: 1, name: 'Good morning' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(formatLongDate(new Date(2026, 11, 20))),
    ).toHaveAttribute('datetime', '2026-12-20');
    await screen.findByText('The NEXUS API is healthy.');
  });

  it('shows the system status, a link card for each module and a placeholder for each unavailable one', async () => {
    renderHome();

    const widgets = screen.getByRole('list', { name: 'Dashboard widgets' });
    expect(within(widgets).getAllByRole('listitem')).toHaveLength(5);

    expect(
      within(widgets).getByRole('region', { name: 'System status' }),
    ).toBeInTheDocument();
    for (const [module, path] of [
      ['Tasks', '/tasks'],
      ['Projects', '/projects'],
      ['Notes', '/notes'],
    ]) {
      const card = within(widgets).getByRole('region', { name: module });
      expect(
        within(card).getByRole('link', { name: `Open ${module}` }),
      ).toHaveAttribute('href', path);
      expect(within(card).queryByText(/not yet available/)).toBeNull();
    }
    for (const module of ['Calendar']) {
      const card = within(widgets).getByRole('region', { name: module });
      expect(
        within(card).getByText(`The ${module} module is not yet available.`),
      ).toBeInTheDocument();
    }
    await screen.findByText('The NEXUS API is healthy.');
  });

  it('gives each card a level 2 heading under the page heading', async () => {
    renderHome();

    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1);
    expect(
      screen
        .getAllByRole('heading', { level: 2 })
        .map((heading) => heading.textContent),
    ).toEqual(['System status', 'Tasks', 'Notes', 'Projects', 'Calendar']);
    await screen.findByText('The NEXUS API is healthy.');
  });
});
