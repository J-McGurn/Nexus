/** Why an entry of a Google calendar was not changed. */
export function readOnlyText(calendar: {
  name: string;
  canModify: boolean;
}): string {
  // A calendar that may be changed holds an event that cannot: a series NEXUS cannot describe, or no connection.
  return calendar.canModify
    ? 'This event cannot be changed in NEXUS. Make this change in Google Calendar, or check the connection in Calendar settings.'
    : `Google calendar “${calendar.name}” is read-only in NEXUS. Make this change in Google Calendar.`;
}

/** What a notice says. */
export function noticeText({
  kind,
  subject,
}: {
  kind: string;
  subject: string | null;
}): string {
  const named = subject ? `“${subject}”` : 'an event';
  switch (kind) {
    case 'editReplacedByProvider':
      return `Your change to ${named} was replaced by a later change in Google Calendar.`;
    case 'providerChangeReplaced':
      return `A change in Google Calendar to ${named} was replaced by your later change.`;
    case 'deleteReplaced':
      return `A deletion and a change to ${named} crossed. The later one was kept.`;
    case 'calendarUnavailable':
      return `Google no longer lists the calendar ${named}. Its events were removed from NEXUS.`;
    case 'reconnectRequired':
      return 'Google needs you to connect again.';
    default:
      return `Google refused a change to ${named}.`;
  }
}

const refusals: Record<string, string> = {
  calendar_read_only: 'this calendar is read-only',
};

/** What an event says while, or after, a change has not reached Google. */
export function sendText(state: string, error: string | null): string | null {
  if (state === 'pending') return 'Sending to Google';
  if (state !== 'failed') return null;
  return `Not sent to Google: ${(error && refusals[error]) || 'Google refused it'}`;
}

/** How long ago a moment was, roughly: "just now", "5 minutes ago". */
export function ago(instant: string, now: number): string {
  const minutes = Math.floor((now - Date.parse(instant)) / 60_000);
  if (minutes < 1) return 'just now';
  const [count, unit] =
    minutes < 60
      ? [minutes, 'minute']
      : minutes < 48 * 60
        ? [Math.floor(minutes / 60), 'hour']
        : [Math.floor(minutes / (24 * 60)), 'day'];
  return `${count} ${unit}${count === 1 ? '' : 's'} ago`;
}

const problems: Record<string, string> = {
  rate_limited: 'Google asked NEXUS to slow down. It will try again later.',
  google_unavailable: 'Google could not be reached. NEXUS will try again.',
  google_refused: 'Google refused the request.',
  invalid_grant: 'Google needs you to connect again.',
  token_unreadable: 'Google needs you to connect again.',
  calendar_unavailable: 'Google no longer lists this calendar.',
  calendar_returned: 'Waiting to be read again.',
};

/** What a sync error code means. */
export function syncProblem(code: string): string {
  return (
    problems[code] ?? 'The last sync did not finish. NEXUS will try again.'
  );
}

export type GoogleReturn =
  | { kind: 'callback'; code: string; state: string }
  | { kind: 'denied' }
  | { kind: 'failed' };

/** What Google's redirect left after the # of the address, if it was that. */
export function readReturn(hash: string): GoogleReturn | null {
  const values = new URLSearchParams(hash.replace(/^#/, ''));
  const kind = values.get('google');
  if (kind === 'denied') return { kind };
  if (kind === 'failed') return { kind };
  if (kind !== 'callback') return null;
  const code = values.get('code');
  const state = values.get('state');
  return code && state ? { kind, code, state } : { kind: 'failed' };
}

const consentAddress = 'https://accounts.google.com/';

/** Sends the browser to Google's consent page, and nowhere else. */
export function goToGoogle(url: string) {
  if (!url.startsWith(consentAddress)) {
    throw new Error('The address to continue at is not Google’s.');
  }
  window.location.assign(url);
}
