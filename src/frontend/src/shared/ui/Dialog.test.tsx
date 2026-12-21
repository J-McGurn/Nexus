import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { Dialog } from './Dialog';

describe('Dialog', () => {
  it('is a modal dialog named by its heading, with its content', () => {
    render(
      <Dialog open onClose={() => {}} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    const dialog = screen.getByRole('dialog', { name: 'Rename project' });
    expect(dialog).toHaveAttribute('open');
    expect(
      screen.getByRole('heading', { level: 2, name: 'Rename project' }),
    ).toBeInTheDocument();
    expect(dialog).toHaveTextContent('Choose a new name.');
  });

  it('renders no content while it is closed', () => {
    render(
      <Dialog open={false} onClose={() => {}} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    expect(screen.queryByText('Choose a new name.')).not.toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('opens and closes as the open prop changes, without reporting its own closing', () => {
    const onClose = vi.fn();
    const { rerender } = render(
      <Dialog open={false} onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    rerender(
      <Dialog open onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );
    expect(screen.getByRole('dialog')).toBeInTheDocument();

    rerender(
      <Dialog open={false} onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(onClose).not.toHaveBeenCalled();
  });

  it('asks to close from the close button', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(
      <Dialog open onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    await user.click(screen.getByRole('button', { name: 'Close' }));

    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('asks to close when the browser closes it, as it does for Escape', () => {
    const onClose = vi.fn();
    render(
      <Dialog open onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    (screen.getByRole('dialog') as HTMLDialogElement).close();

    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('asks to close on a click on the backdrop, but not on a click inside the dialog', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(
      <Dialog open onClose={onClose} title="Rename project">
        <p>Choose a new name.</p>
      </Dialog>,
    );

    await user.click(screen.getByText('Choose a new name.'));
    expect(onClose).not.toHaveBeenCalled();

    // The backdrop is part of the dialog element itself.
    await user.click(screen.getByRole('dialog'));
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
