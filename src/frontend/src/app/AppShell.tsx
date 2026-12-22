import { useEffect, useRef, useState } from 'react';
import { Link, Outlet, useLocation } from 'react-router';
import { AccountMenu } from '../features/auth/AccountMenu';
import { Button } from '../shared/ui/Button';
import { Icon } from '../shared/ui/Icon';
import { AppearanceDialog } from './AppearanceDialog';
import { PrimaryNav } from './PrimaryNav';
import './AppShell.css';

export function AppShell() {
  // Only affects narrow screens, where the navigation is a menu. On wide screens it is always shown.
  // The menu remembers the history entry it was opened on, so any navigation closes it.
  const { key: locationKey } = useLocation();
  const [openedAt, setOpenedAt] = useState<string | null>(null);
  if (openedAt !== null && openedAt !== locationKey) {
    // Reset rather than just compare, so going back to the entry it was opened on does not reopen it.
    setOpenedAt(null);
  }
  const menuOpen = openedAt === locationKey;
  const menuButton = useRef<HTMLButtonElement>(null);
  const main = useRef<HTMLElement>(null);

  useEffect(() => {
    if (!menuOpen) return;
    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setOpenedAt(null);
        menuButton.current?.focus();
      }
    }
    // The open menu covers the page content, so focus must not move on into it.
    // Closing the menu uncovers the content that receives focus.
    function closeWhenFocusEntersContent(event: FocusEvent) {
      if (
        event.target instanceof Node &&
        main.current?.contains(event.target)
      ) {
        setOpenedAt(null);
      }
    }
    document.addEventListener('keydown', closeOnEscape);
    document.addEventListener('focusin', closeWhenFocusEntersContent);
    return () => {
      document.removeEventListener('keydown', closeOnEscape);
      document.removeEventListener('focusin', closeWhenFocusEntersContent);
    };
  }, [menuOpen]);

  return (
    <>
      <a className="skip-link" href="#main">
        Skip to main content
      </a>
      <div className="app-shell">
        <header className="app-header">
          <Button
            ref={menuButton}
            variant="quiet"
            className="menu-button"
            aria-expanded={menuOpen}
            aria-controls="primary-navigation"
            onClick={() => setOpenedAt(menuOpen ? null : locationKey)}
          >
            <Icon name={menuOpen ? 'close' : 'menu'} />
            Menu
          </Button>
          <Link className="app-brand" to="/">
            NEXUS
          </Link>
          <AppearanceDialog />
          <AccountMenu />
        </header>
        <PrimaryNav open={menuOpen} />
        {menuOpen && (
          <button
            type="button"
            className="menu-scrim"
            tabIndex={-1}
            aria-label="Close menu"
            onClick={() => setOpenedAt(null)}
          />
        )}
        <main ref={main} id="main" className="app-main" tabIndex={-1}>
          <Outlet />
        </main>
      </div>
    </>
  );
}
