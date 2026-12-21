import { createContext, useContext } from 'react';
import type { CurrentUser } from './api';

/** Why there is no session. It decides what the sign-in page says, and whether it returns to the page. */
export type AnonymousReason = 'initial' | 'expired' | 'signed-out';

export type AuthState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'anonymous'; reason: AnonymousReason }
  | { status: 'authenticated'; user: CurrentUser };

export interface AuthContextValue {
  state: AuthState;
  /** Resolves when signed in. Rejects with an `ApiError` that the form turns into messages. */
  signIn: (email: string, password: string) => Promise<void>;
  /** Creates the account and signs in. Rejects like `signIn`. */
  register: (email: string, password: string) => Promise<void>;
  signOut: () => Promise<void>;
  /** Asks the server again who the user is, after a failure. */
  retry: () => void;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

/** The authentication state and its actions. Must be used inside `AuthProvider`. */
export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider.');
  }
  return value;
}
