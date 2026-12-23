import { useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { ApiError } from '../../shared/api/http';
import { useApiResource } from '../../shared/api/useApiResource';
import { Button } from '../../shared/ui/Button';
import { Checkbox } from '../../shared/ui/Checkbox';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import {
  completeGoogleAuthorisation,
  disconnectGoogle,
  dismissNotice,
  getGoogleStatus,
  listGoogleCalendars,
  listNotices,
  selectGoogleCalendar,
  startGoogleAuthorisation,
  syncGoogleNow,
  type GoogleCalendar,
  type GoogleStatus,
} from './googleApi';
import {
  ago,
  goToGoogle,
  noticeText,
  readReturn,
  syncProblem,
} from './googleText';

const reason = (error: unknown) =>
  error instanceof ApiError
    ? (Object.values(error.fieldErrors)[0]?.[0] ?? error.message)
    : 'Something went wrong.';

/** How often the status is asked for again while the page is open. */
const refreshMilliseconds = 30_000;

export function GoogleSettings() {
  const location = useLocation();
  const navigate = useNavigate();
  // What Google sent back is read once, and then taken out of the address.
  const [returned] = useState(() => readReturn(location.hash));
  const handled = useRef(false);
  const status = useApiResource('google-status', getGoogleStatus);
  const [finishing, setFinishing] = useState(returned?.kind === 'callback');
  const [message, setMessage] = useState('');
  const [problem, setProblem] = useState<string | null>(
    returned?.kind === 'denied'
      ? 'Google was not connected, because the request was declined.'
      : returned?.kind === 'failed'
        ? 'Google could not be connected. Try again.'
        : null,
  );
  const { refresh } = status;

  useEffect(() => {
    if (!returned || handled.current) return;
    handled.current = true;
    void navigate({ hash: '' }, { replace: true });
    if (returned.kind !== 'callback') return;
    completeGoogleAuthorisation(returned.code, returned.state).then(
      () => {
        setFinishing(false);
        setMessage('Google is connected. Choose which calendars to show.');
        refresh();
      },
      (error: unknown) => {
        setFinishing(false);
        setProblem(reason(error));
        refresh();
      },
    );
  }, [returned, navigate, refresh]);

  useEffect(() => {
    const timer = window.setInterval(refresh, refreshMilliseconds);
    window.addEventListener('focus', refresh);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener('focus', refresh);
    };
  }, [refresh]);

  async function connect() {
    setProblem(null);
    setMessage('');
    try {
      goToGoogle(await startGoogleAuthorisation());
    } catch (error) {
      setProblem(reason(error));
    }
  }

  return (
    <section className="cal-settings" aria-labelledby="google-heading">
      <h2 id="google-heading">Google Calendar</h2>
      <p role="status">{finishing ? '' : message}</p>
      {problem && <FormAlert>{problem}</FormAlert>}
      {finishing && <LoadingState label="Connecting Google…" />}
      {!finishing && status.state.kind === 'loading' && (
        <LoadingState label="Loading Google Calendar…" />
      )}
      {!finishing && status.state.kind === 'error' && (
        <FormAlert>
          <p>Google Calendar could not be loaded. {status.state.message}</p>
          <Button variant="quiet" onClick={status.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {!finishing && status.state.kind === 'success' && (
        <Connection
          status={status.state.value}
          onConnect={connect}
          onChanged={refresh}
          onMessage={(text) => {
            setProblem(null);
            setMessage(text);
          }}
          onProblem={(text) => {
            setMessage('');
            setProblem(text);
          }}
        />
      )}
    </section>
  );
}

interface ConnectionProps {
  status: GoogleStatus;
  onConnect: () => void;
  onChanged: () => void;
  onMessage: (text: string) => void;
  onProblem: (text: string) => void;
}

function Privacy() {
  return (
    <p className="muted">
      NEXUS reads the list of your Google calendars and the events of those you
      choose. It changes an event in Google only when you change it here, in a
      calendar you let it change, and Google sends nobody a message about it.
      NEXUS keeps how many guests an event has, not who they are, and never sees
      your Google password. Disconnecting removes what was read from NEXUS.
    </p>
  );
}

function Connection(props: ConnectionProps) {
  const { status } = props;
  if (!status.configured) {
    return (
      <p>
        Google Calendar is not set up for this installation of NEXUS. The setup
        guide in the project’s documentation describes what it needs.
      </p>
    );
  }
  if (status.state === 'none') {
    return (
      <>
        <p>Show your Google calendars beside your NEXUS calendar.</p>
        <Privacy />
        <Button onClick={props.onConnect}>Connect Google Calendar</Button>
      </>
    );
  }
  return <Connected {...props} />;
}

function Connected({
  status,
  onConnect,
  onChanged,
  onMessage,
  onProblem,
}: ConnectionProps) {
  const [now] = useState(() => Date.now());
  const [confirming, setConfirming] = useState(false);
  const [disconnecting, setDisconnecting] = useState({
    pending: false,
    error: null as string | null,
  });
  const [asking, setAsking] = useState(false);
  const reconnect = status.state === 'needsReconnection';

  async function syncNow() {
    setAsking(true);
    try {
      await syncGoogleNow();
      onMessage('NEXUS is reading Google Calendar now.');
      onChanged();
    } catch (error) {
      onProblem(reason(error));
    }
    setAsking(false);
  }

  async function disconnect() {
    setDisconnecting({ pending: true, error: null });
    try {
      await disconnectGoogle();
    } catch (error) {
      setDisconnecting({ pending: false, error: reason(error) });
      return;
    }
    setDisconnecting({ pending: false, error: null });
    setConfirming(false);
    onMessage('Google is disconnected.');
    onChanged();
  }

  return (
    <>
      {reconnect && (
        <FormAlert>
          <p>
            Google needs you to connect again. What was read before is still
            shown, and is not being updated.
          </p>
          <Button onClick={onConnect}>Reconnect</Button>
        </FormAlert>
      )}
      <dl className="cal-details">
        <dt>Account</dt>
        <dd>{status.accountLabel}</dd>
        <dt>Last synced</dt>
        <dd>{status.lastSyncUtc ? ago(status.lastSyncUtc, now) : 'Not yet'}</dd>
        {!reconnect && status.lastError && (
          <>
            <dt>Problem</dt>
            <dd>{syncProblem(status.lastError)}</dd>
          </>
        )}
      </dl>
      {!reconnect && (
        <Button variant="quiet" disabled={asking} onClick={syncNow}>
          Sync now
        </Button>
      )}
      <Calendars
        lastSync={status.lastSyncUtc}
        onMessage={onMessage}
        onProblem={onProblem}
      />
      <Notices lastSync={status.lastSyncUtc} onProblem={onProblem} />
      <Privacy />
      <Button
        variant="quiet"
        className="button--danger"
        onClick={() => {
          setDisconnecting({ pending: false, error: null });
          setConfirming(true);
        }}
      >
        Disconnect Google
      </Button>
      <ConfirmDialog
        open={confirming}
        title="Disconnect Google?"
        confirmLabel="Disconnect"
        pendingLabel="Disconnecting…"
        pending={disconnecting.pending}
        error={disconnecting.error}
        onConfirm={disconnect}
        onCancel={() => setConfirming(false)}
      >
        <p>
          NEXUS will stop syncing and remove your Google events from this
          calendar. Your Google calendars and their events are not changed.
        </p>
        {status.unsentChanges > 0 && (
          <p>
            {status.unsentChanges === 1
              ? 'One change made here has not been sent to Google, and will be lost.'
              : `${status.unsentChanges} changes made here have not been sent to Google, and will be lost.`}
          </p>
        )}
      </ConfirmDialog>
    </>
  );
}

function hintFor(calendar: GoogleCalendar): string | undefined {
  if (!calendar.isAvailable) return syncProblem('calendar_unavailable');
  return calendar.syncError ? syncProblem(calendar.syncError) : undefined;
}

function Calendars({
  lastSync,
  onMessage,
  onProblem,
}: {
  lastSync: string | null;
  onMessage: (text: string) => void;
  onProblem: (text: string) => void;
}) {
  // Read again after each sync, which can find new calendars.
  const calendars = useApiResource(
    `google-calendars:${lastSync}`,
    listGoogleCalendars,
  );
  const [pending, setPending] = useState<string | null>(null);
  const list =
    calendars.state.kind === 'success'
      ? calendars.state.value
      : calendars.lastValue;

  async function change(
    calendar: GoogleCalendar,
    values: { isSelected?: boolean; canModify?: boolean },
    said: string,
  ) {
    setPending(calendar.calendarId);
    try {
      await selectGoogleCalendar(calendar, values);
      onMessage(said);
    } catch (error) {
      onProblem(reason(error));
    }
    calendars.refresh();
    setPending(null);
  }

  if (!list) {
    return calendars.state.kind === 'error' ? (
      <FormAlert>
        <p>Your Google calendars could not be loaded.</p>
        <Button variant="quiet" onClick={calendars.reload}>
          Try again
        </Button>
      </FormAlert>
    ) : (
      <LoadingState label="Loading Google calendars…" />
    );
  }
  return (
    <fieldset className="cal-google-calendars">
      <legend>Calendars to show</legend>
      {list.map((calendar) => (
        <div key={calendar.calendarId} className="cal-google-calendar">
          <Checkbox
            label={calendar.name}
            hint={hintFor(calendar)}
            checked={calendar.isSelected}
            disabled={pending !== null}
            onChange={(event) =>
              void change(
                calendar,
                { isSelected: event.target.checked },
                event.target.checked
                  ? `${calendar.name} will be shown. Its events arrive with the next sync.`
                  : `${calendar.name} is no longer shown.`,
              )
            }
          />
          {calendar.isSelected &&
            (['owner', 'writer', 'writerWithoutPrivateAccess'].includes(
              calendar.accessRole,
            ) ? (
              <Checkbox
                label={`Let NEXUS change events in ${calendar.name}`}
                checked={calendar.canModify}
                disabled={pending !== null}
                onChange={(event) =>
                  void change(
                    calendar,
                    { canModify: event.target.checked },
                    event.target.checked
                      ? `NEXUS can now change events in ${calendar.name}.`
                      : `${calendar.name} is now read only in NEXUS.`,
                  )
                }
              />
            ) : (
              <p className="muted">
                Read only: you cannot change it in Google.
              </p>
            ))}
        </div>
      ))}
    </fieldset>
  );
}

function Notices({
  lastSync,
  onProblem,
}: {
  lastSync: string | null;
  onProblem: (text: string) => void;
}) {
  const notices = useApiResource(`google-notices:${lastSync}`, listNotices);
  const list =
    notices.state.kind === 'success' ? notices.state.value : notices.lastValue;
  if (!list?.length) return null;

  async function dismiss(id: string) {
    try {
      await dismissNotice(id);
    } catch (error) {
      onProblem(reason(error));
    }
    notices.refresh();
  }

  return (
    <>
      <h3>Notices</h3>
      <ul className="cal-notices">
        {list.map((notice) => (
          <li key={notice.id}>
            <span>{noticeText(notice)}</span>
            <Button variant="quiet" onClick={() => void dismiss(notice.id)}>
              Dismiss
              <span className="visually-hidden">: {noticeText(notice)}</span>
            </Button>
          </li>
        ))}
      </ul>
    </>
  );
}
