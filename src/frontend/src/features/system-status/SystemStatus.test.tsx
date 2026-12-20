import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import {
  healthyReport,
  jsonResponse,
  unavailableProblem,
} from '../../test/responses';
import { SystemStatus } from './SystemStatus';

describe('SystemStatus', () => {
  it('shows a loading message, then the health report', async () => {
    let respond: (response: Response) => void = () => {};
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockReturnValue(
          new Promise<Response>((resolve) => (respond = resolve)),
        ),
    );

    render(<SystemStatus />);

    expect(screen.getByText('Checking the NEXUS API…')).toBeInTheDocument();
    expect(
      screen.getByRole('region', { name: 'System status' }),
    ).toHaveAttribute('aria-busy', 'true');

    respond(jsonResponse(healthyReport));

    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
    expect(screen.getByText('database')).toBeInTheDocument();
    expect(
      screen.queryByText('Checking the NEXUS API…'),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole('region', { name: 'System status' }),
    ).toHaveAttribute('aria-busy', 'false');
  });

  it('announces the reason when the API reports a problem, and recovers on retry', async () => {
    const user = userEvent.setup();
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(
        jsonResponse(
          unavailableProblem,
          { status: 503 },
          'application/problem+json',
        ),
      )
      .mockResolvedValueOnce(jsonResponse(healthyReport));
    vi.stubGlobal('fetch', fetchMock);

    render(<SystemStatus />);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      unavailableProblem.detail,
    );

    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('reports an unreachable API', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockRejectedValue(new TypeError('Failed to fetch')),
    );

    render(<SystemStatus />);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The NEXUS API could not be reached.',
    );
  });

  it('reports a response with an unexpected shape', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(jsonResponse({ unexpected: true })),
    );

    render(<SystemStatus />);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The NEXUS API returned an unexpected response.',
    );
  });

  it('can be operated from the keyboard', async () => {
    const user = userEvent.setup();
    const fetchMock = vi
      .fn()
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
      .mockResolvedValueOnce(jsonResponse(healthyReport));
    vi.stubGlobal('fetch', fetchMock);

    render(<SystemStatus />);
    await screen.findByRole('alert');

    await user.tab();
    expect(screen.getByRole('button', { name: 'Try again' })).toHaveFocus();
    await user.keyboard('{Enter}');

    expect(
      await screen.findByText('The NEXUS API is healthy.'),
    ).toBeInTheDocument();
  });
});
