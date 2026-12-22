import { useState } from 'react';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { Icon } from '../../shared/ui/Icon';
import { ApiError } from '../../shared/api/http';
import { finishSignOut, saveBeforeSignOut } from '../../shared/signOutGuards';
import { useAuth } from './authContext';

/** A header button that opens the account dialog: who is signed in, and a way to sign out. */
export function AccountMenu() {
  const { state, signOut } = useAuth();
  const [open, setOpen] = useState(false);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [unsaved, setUnsaved] = useState(false);

  if (state.status !== 'authenticated') return null;
  const accountId = state.user.id;

  async function onSignOut() {
    setPending(true);
    setError(null);
    // The first press saves what is unsaved. If something cannot be saved, the second signs out all the same.
    if (!unsaved && (await saveBeforeSignOut(accountId))) {
      setPending(false);
      setUnsaved(true);
      return;
    }
    try {
      await signOut();
      finishSignOut(accountId);
    } catch (failure) {
      setPending(false);
      setError(
        failure instanceof ApiError && failure.status === null
          ? 'NEXUS could not be reached, so you are still signed in. Try again.'
          : 'You could not be signed out. Try again.',
      );
    }
  }

  return (
    <>
      <Button
        variant="quiet"
        className="account-button"
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        <Icon name="account" />
        <span className="header-action-label">Account</span>
      </Button>
      <Dialog
        open={open}
        onClose={() => {
          setOpen(false);
          setError(null);
          setUnsaved(false);
        }}
        title="Account"
      >
        <p>
          Signed in as{' '}
          <strong className="account-email">{state.user.email}</strong>
        </p>
        {error && (
          <p role="alert" className="form-error">
            <Icon name="warning" />
            <span>{error}</span>
          </p>
        )}
        {unsaved && (
          <p role="alert" className="form-error">
            <Icon name="warning" />
            <span>
              Some notes are not saved. If you sign out, their text stays in
              this browser, and is offered to you again when you sign in here.
            </span>
          </p>
        )}
        <div className="dialog-actions">
          <Button onClick={onSignOut} disabled={pending}>
            {pending
              ? 'Signing out…'
              : unsaved
                ? 'Sign out anyway'
                : 'Sign out'}
          </Button>
        </div>
      </Dialog>
    </>
  );
}
