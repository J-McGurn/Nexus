import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useNavigate } from 'react-router';
import { beforeEach, describe, expect, it } from 'vitest';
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

describe('AppShell navigation', () => {
  beforeEach(() => {
    stubApi({ signedInAs: defaultAccount });
  });

  it('lists every module, and only the implemented ones are links', async () => {
    await renderAt('/');
    const nav = screen.getByRole('navigation', { name: 'Primary' });

    expect(
      within(nav)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Home',
      'Tasks',
      'Notes',
      'Projects',
      'Calendar (not yet available)',
    ]);
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Home', 'Tasks', 'Notes', 'Projects']);
    await screen.findByText('The NEXUS API is healthy.');
  });

  it('marks a module as current on its list and on the pages of its records', async () => {
    const { unmount } = await renderAt('/projects');
    expect(screen.getByRole('link', { name: 'Projects' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    unmount();

    await renderAt('/projects/00000000-0000-4000-8000-000000000000');
    expect(screen.getByRole('link', { name: 'Projects' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(screen.getByRole('link', { name: 'Home' })).not.toHaveAttribute(
      'aria-current',
    );
    await screen.findByRole('heading', { level: 1, name: 'Project not found' });
  });

  it('marks Home as the current page, and nothing on other pages', async () => {
    const { unmount } = await renderAt('/');
    expect(screen.getByRole('link', { name: 'Home' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    await screen.findByText('The NEXUS API is healthy.');
    unmount();

    await renderAt('/does-not-exist');
    expect(screen.getByRole('link', { name: 'Home' })).not.toHaveAttribute(
      'aria-current',
    );
  });

  it('keeps unavailable modules out of the tab order', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');
    const nav = screen.getByRole('navigation', { name: 'Primary' });

    const focusable = [];
    for (let i = 0; i < 9; i += 1) {
      await user.tab();
      focusable.push(document.activeElement);
    }

    expect(
      focusable.filter((element) => element && nav.contains(element)),
    ).toEqual(
      ['Home', 'Tasks', 'Notes', 'Projects'].map((name) =>
        within(nav).getByRole('link', { name }),
      ),
    );
  });

  it('opens and closes the menu from the keyboard, returning focus to the menu button', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');
    const menuButton = screen.getByRole('button', { name: 'Menu' });
    expect(menuButton).toHaveAttribute('aria-controls', 'primary-navigation');
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');

    menuButton.focus();
    await user.keyboard('{Enter}');
    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: 'Close menu' })).toBeVisible();

    await user.tab();
    expect(screen.getByRole('link', { name: 'NEXUS' })).toHaveFocus();
    await user.tab();
    expect(screen.getByRole('button', { name: 'Appearance' })).toHaveFocus();
    await user.tab();
    expect(screen.getByRole('button', { name: 'Account' })).toHaveFocus();
    await user.tab();
    expect(screen.getByRole('link', { name: 'Home' })).toHaveFocus();
    await user.keyboard('{Escape}');

    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(menuButton).toHaveFocus();
    expect(
      screen.queryByRole('button', { name: 'Close menu' }),
    ).not.toBeInTheDocument();
  });

  it('closes the menu when the backdrop is clicked or a link is followed', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');
    const menuButton = screen.getByRole('button', { name: 'Menu' });

    await user.click(menuButton);
    await user.click(screen.getByRole('button', { name: 'Close menu' }));
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');

    await user.click(menuButton);
    await user.click(screen.getByRole('link', { name: 'Home' }));
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  });

  it('closes the menu when the brand link is followed', async () => {
    const user = userEvent.setup();
    await renderAt('/');
    await screen.findByText('The NEXUS API is healthy.');
    const menuButton = screen.getByRole('button', { name: 'Menu' });

    await user.click(menuButton);
    await user.click(screen.getByRole('link', { name: 'NEXUS' }));

    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  });

  it('closes the menu on back and forward navigation, and does not reopen it', async () => {
    const user = userEvent.setup();
    function HistoryButtons() {
      const navigate = useNavigate();
      return (
        <>
          <button type="button" onClick={() => navigate(-1)}>
            History back
          </button>
          <button type="button" onClick={() => navigate(1)}>
            History forward
          </button>
        </>
      );
    }
    render(
      <MemoryRouter initialEntries={['/', '/does-not-exist']} initialIndex={1}>
        <HistoryButtons />
        <App />
      </MemoryRouter>,
    );
    const menuButton = await screen.findByRole('button', { name: 'Menu' });

    await user.click(menuButton);
    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    await user.click(screen.getByRole('button', { name: 'History back' }));
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    await screen.findByText('The NEXUS API is healthy.');

    await user.click(screen.getByRole('button', { name: 'History forward' }));
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(
      screen.getByRole('heading', { level: 1, name: 'Page not found' }),
    ).toBeInTheDocument();

    // Opened on one entry, then back to it: the menu stays closed.
    await user.click(menuButton);
    await user.click(screen.getByRole('button', { name: 'History back' }));
    await user.click(screen.getByRole('button', { name: 'History forward' }));
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  });

  it('closes the menu rather than moving focus into the content behind it', async () => {
    const user = userEvent.setup();
    stubApi({ signedInAs: defaultAccount, health: 'network-error' });
    await renderAt('/');
    await screen.findByRole('alert');
    const menuButton = screen.getByRole('button', { name: 'Menu' });

    await user.click(menuButton);
    screen.getByRole('link', { name: 'Home' }).focus();
    expect(menuButton).toHaveAttribute('aria-expanded', 'true');

    // Through the other links of the menu, and then on into the content.
    await user.tab();
    await user.tab();
    await user.tab();
    expect(screen.getByRole('link', { name: 'Projects' })).toHaveFocus();
    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    await user.tab();

    expect(screen.getByRole('button', { name: 'Try again' })).toHaveFocus();
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  });
});
