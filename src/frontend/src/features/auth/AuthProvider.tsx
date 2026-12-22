import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import { clearAntiforgeryToken } from '../../shared/api/antiforgery';
import { ApiError, setUnauthorizedHandler } from '../../shared/api/http';
import { changeAccount } from '../../shared/signOutGuards';
import {
  fetchCurrentUser,
  registerRequest,
  signInRequest,
  signOutRequest,
  type CurrentUser,
} from './api';
import { AuthContext, type AuthState } from './authContext';

/**
 * Asks the server who the user is, and holds the answer. The session itself is an HTTP-only cookie that script
 * cannot read, so nothing about it is stored in the browser. When any request later reports that the session has
 * ended (401), the state becomes anonymous and the protected routes send the user to sign in.
 */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    fetchCurrentUser(controller.signal).then(
      (user) =>
        setState(
          user
            ? { status: 'authenticated', user }
            : { status: 'anonymous', reason: 'initial' },
        ),
      (error: unknown) => {
        if (controller.signal.aborted) return;
        setState({
          status: 'error',
          message:
            error instanceof ApiError
              ? error.message
              : 'Your account could not be loaded.',
        });
      },
    );
    return () => controller.abort();
  }, [attempt]);

  // Any request that needed a session and was refused ends it. Only a signed-in state can expire.
  useEffect(() => {
    setUnauthorizedHandler(() => {
      clearAntiforgeryToken();
      setState((current) =>
        current.status === 'authenticated'
          ? { status: 'anonymous', reason: 'expired' }
          : current,
      );
    });
    return () => setUnauthorizedHandler(null);
  }, []);

  const startSession = useCallback((user: CurrentUser) => {
    // The antiforgery token is bound to the identity it was issued for, so the old one is no use now.
    clearAntiforgeryToken();
    setState({ status: 'authenticated', user });
  }, []);

  const signIn = useCallback(
    async (email: string, password: string) => {
      startSession(await signInRequest(email, password));
    },
    [startSession],
  );

  const register = useCallback(
    async (email: string, password: string) => {
      startSession(await registerRequest(email, password));
    },
    [startSession],
  );

  const signOut = useCallback(async () => {
    try {
      await signOutRequest();
    } catch (error) {
      // A session that had already ended is signed out as well. Anything else is reported and the user stays signed in.
      if (!(error instanceof ApiError && error.status === 401)) throw error;
    }
    clearAntiforgeryToken();
    setState({ status: 'anonymous', reason: 'signed-out' });
  }, []);

  const retry = useCallback(() => {
    setState({ status: 'loading' });
    setAttempt((current) => current + 1);
  }, []);

  // Nothing held for one account may be sent once the session is no longer that account's.
  const accountId = state.status === 'authenticated' ? state.user.id : null;
  useEffect(() => changeAccount(accountId), [accountId]);

  const value = useMemo(
    () => ({ state, signIn, register, signOut, retry }),
    [state, signIn, register, signOut, retry],
  );

  return <AuthContext value={value}>{children}</AuthContext>;
}
