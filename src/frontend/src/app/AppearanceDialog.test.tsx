import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { AppearanceProvider } from '../shared/appearance/AppearanceProvider';
import { storageKey } from '../shared/appearance/appearance';
import { AppearanceDialog } from './AppearanceDialog';

function renderDialog() {
  return render(
    <AppearanceProvider>
      <AppearanceDialog />
    </AppearanceProvider>,
  );
}

describe('AppearanceDialog', () => {
  it('opens from its button with the current theme and accent selected', async () => {
    const user = userEvent.setup();
    renderDialog();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Appearance' }));

    const dialog = screen.getByRole('dialog', { name: 'Appearance' });
    expect(
      within(dialog).getByRole('radio', { name: 'Match my device' }),
    ).toBeChecked();
    expect(within(dialog).getByRole('radio', { name: 'Blue' })).toBeChecked();
    expect(
      within(dialog)
        .getAllByRole('group')
        .map((group) => group.textContent),
    ).toEqual([
      expect.stringContaining('Theme'),
      expect.stringContaining('Accent colour'),
    ]);
  });

  it('applies and saves a theme and an accent as they are chosen', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));

    await user.click(screen.getByRole('radio', { name: 'Dark' }));
    await user.click(screen.getByRole('radio', { name: 'Teal' }));

    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
    expect(document.documentElement).toHaveAttribute('data-accent', 'teal');
    expect(
      JSON.parse(window.localStorage.getItem(storageKey) ?? 'null'),
    ).toEqual({ theme: 'dark', accent: 'teal' });

    await user.click(screen.getByRole('radio', { name: 'Match my device' }));
    expect(document.documentElement).not.toHaveAttribute('data-theme');
  });

  it('applies a saved appearance when the application starts', () => {
    window.localStorage.setItem(
      storageKey,
      JSON.stringify({ theme: 'light', accent: 'violet' }),
    );

    renderDialog();

    expect(document.documentElement).toHaveAttribute('data-theme', 'light');
    expect(document.documentElement).toHaveAttribute('data-accent', 'violet');
  });

  it('closes from the Done button and keeps the choice', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(screen.getByRole('button', { name: 'Appearance' }));
    await user.click(screen.getByRole('radio', { name: 'Rose' }));

    await user.click(screen.getByRole('button', { name: 'Done' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(document.documentElement).toHaveAttribute('data-accent', 'rose');
  });

  it('lets the keyboard open it and choose an option', async () => {
    const user = userEvent.setup();
    renderDialog();
    screen.getByRole('button', { name: 'Appearance' }).focus();

    await user.keyboard('{Enter}');
    const dialog = screen.getByRole('dialog', { name: 'Appearance' });
    await user.click(within(dialog).getByRole('radio', { name: 'Light' }));
    await user.keyboard('{ArrowDown}');

    expect(within(dialog).getByRole('radio', { name: 'Dark' })).toBeChecked();
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
  });
});
