import { useState } from 'react';
import { Button } from '../../shared/ui/Button';
import type { SaveStatus as Status } from './noteSession';

const texts: Record<Status, string> = {
  saved: 'Saved',
  editing: 'Editing…',
  saving: 'Saving…',
  failed: 'Save failed',
  conflict: 'Changed in another window',
  titleRequired: 'Not saved: title required',
  signedOut: 'Signed out. Changes are kept on this device',
  gone: 'Not saved: this note no longer exists',
};

const timeOf = (instant: string) =>
  new Intl.DateTimeFormat(undefined, {
    hour: '2-digit',
    minute: '2-digit',
  }).format(new Date(instant));

/**
 * Where the note stands against the server. What is read out is kept apart from what is shown: a save that ends or
 * fails is announced once, and typing is not.
 */
export function SaveStatus({
  status,
  updatedUtc,
  onRetry,
}: {
  status: Status;
  updatedUtc: string;
  onRetry: () => void;
}) {
  const [seen, setSeen] = useState(status);
  const [announcement, setAnnouncement] = useState('');
  if (seen !== status) {
    setSeen(status);
    if (status === 'editing') setAnnouncement('');
    else if (status !== 'saving') setAnnouncement(texts[status]);
  }

  return (
    <div className={`note-save note-save--${status}`}>
      <span className="note-save-dot" aria-hidden="true" />
      <span data-testid="save-status">
        {status === 'saved'
          ? `${texts.saved} ${timeOf(updatedUtc)}`
          : texts[status]}
      </span>
      {status === 'failed' && (
        <Button variant="quiet" onClick={onRetry}>
          Retry
        </Button>
      )}
      <span role="status" className="visually-hidden">
        {announcement}
      </span>
    </div>
  );
}
