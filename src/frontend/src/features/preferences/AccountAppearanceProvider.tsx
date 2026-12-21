import { useMemo, type ReactNode } from 'react';
import { AppearanceProvider } from '../../shared/appearance/AppearanceProvider';
import { useAuth } from '../auth/authContext';
import { createAccountAppearance } from './accountAppearance';

/**
 * Connects the appearance to the signed-in account. While the session is being checked, or could not be checked,
 * who is signed in is unknown, and the appearance stays as it was painted.
 */
export function AccountAppearanceProvider({
  children,
}: {
  children: ReactNode;
}) {
  const { state } = useAuth();
  const known =
    state.status === 'anonymous' || state.status === 'authenticated';
  const userId = state.status === 'authenticated' ? state.user.id : null;

  const account = useMemo(() => {
    if (!known) return undefined;
    return userId ? createAccountAppearance(userId) : null;
  }, [known, userId]);

  return <AppearanceProvider account={account}>{children}</AppearanceProvider>;
}
