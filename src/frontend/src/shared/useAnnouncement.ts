import { useEffect, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';

/**
 * The text of a page's polite status region. A page that was reached with a message in the router state, such as
 * after deleting a record, announces it once. The message is set just after the region exists, so that it is read
 * out, and is then removed from the history entry, so that reloading does not repeat it.
 */
export function useAnnouncement(): [string, (message: string) => void] {
  const location = useLocation();
  const navigate = useNavigate();
  const [announcement, setAnnouncement] = useState('');
  const state = location.state as { message?: unknown } | null;
  const arrived = typeof state?.message === 'string' ? state.message : '';
  const { pathname, search, hash } = location;

  useEffect(() => {
    if (!arrived) return;
    queueMicrotask(() => {
      setAnnouncement(arrived);
      void navigate({ pathname, search, hash }, { replace: true, state: null });
    });
  }, [arrived, pathname, search, hash, navigate]);

  return [announcement, setAnnouncement];
}
