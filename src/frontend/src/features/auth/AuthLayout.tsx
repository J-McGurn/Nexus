import { Link, Navigate, Outlet, useSearchParams } from 'react-router';
import { AppearanceDialog } from '../../app/AppearanceDialog';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { LoadingState } from '../../shared/ui/LoadingState';
import { useAuth } from './authContext';
import { returnToParameter, safeReturnPath } from './returnTo';
import './Auth.css';

/**
 * The frame for the sign-in and registration pages: the brand and the Appearance control, so that an
 * anonymous visitor keeps the device-local appearance, and a centred main area. A signed-in user who arrives here
 * is sent on to the page they were heading for.
 */
export function AuthLayout() {
  const { state, retry } = useAuth();
  const [params] = useSearchParams();

  if (state.status === 'authenticated') {
    return (
      <Navigate replace to={safeReturnPath(params.get(returnToParameter))} />
    );
  }

  return (
    <>
      <a className="skip-link" href="#main">
        Skip to main content
      </a>
      <div className="auth-shell">
        <header className="app-header">
          <Link className="app-brand" to="/">
            NEXUS
          </Link>
          <AppearanceDialog />
        </header>
        <main id="main" className="auth-main">
          {state.status === 'loading' && (
            <LoadingState label="Checking your session…" />
          )}
          {state.status === 'error' && (
            <EmptyState
              icon="warning"
              title="Your account could not be loaded."
              action={<Button onClick={retry}>Try again</Button>}
            >
              {state.message}
            </EmptyState>
          )}
          {state.status === 'anonymous' && <Outlet />}
        </main>
      </div>
    </>
  );
}
