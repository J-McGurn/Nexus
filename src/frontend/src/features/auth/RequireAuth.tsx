import { Navigate, Outlet, useLocation } from 'react-router';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { LoadingState } from '../../shared/ui/LoadingState';
import { useAuth } from './authContext';
import { signInPath } from './returnTo';

/**
 * Lets only a signed-in user through to the routes inside it. Others are sent to sign in, and brought back to the
 * page they asked for afterwards, unless they chose to sign out. The check is a convenience for the interface:
 * the API enforces authentication on every request itself.
 */
export function RequireAuth() {
  const { state, retry } = useAuth();
  const location = useLocation();

  switch (state.status) {
    case 'loading':
      return (
        <section className="auth-status" aria-label="Your session">
          <LoadingState label="Checking your session…" />
        </section>
      );
    case 'error':
      return (
        <section className="auth-status" aria-label="Your session">
          <EmptyState
            icon="warning"
            title="Your account could not be loaded."
            action={<Button onClick={retry}>Try again</Button>}
          >
            {state.message}
          </EmptyState>
        </section>
      );
    case 'anonymous':
      return (
        <Navigate
          replace
          to={
            state.reason === 'signed-out'
              ? '/sign-in'
              : signInPath(
                  `${location.pathname}${location.search}${location.hash}`,
                )
          }
          state={{ reason: state.reason }}
        />
      );
    case 'authenticated':
      return <Outlet />;
  }
}
