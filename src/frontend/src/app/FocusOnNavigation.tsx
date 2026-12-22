import { useEffect, useRef } from 'react';
import { useLocation } from 'react-router';

// The sign-in pages move focus themselves.
const authPaths = ['/sign-in', '/register'];

/**
 * After a client-side navigation, moves focus to the new page's main content. The link that was followed may be
 * gone, and a screen reader user must be told that the page changed. Focus does not move on the first load. The
 * previous path is compared rather than a "first render" flag, because StrictMode runs effects twice.
 */
export function FocusOnNavigation() {
  const { pathname } = useLocation();
  const rendered = useRef(pathname);

  useEffect(() => {
    if (rendered.current === pathname) return;
    rendered.current = pathname;
    if (!authPaths.includes(pathname)) {
      document.getElementById('main')?.focus();
    }
  }, [pathname]);

  return null;
}
