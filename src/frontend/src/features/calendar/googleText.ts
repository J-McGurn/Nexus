/** Why an entry of a Google calendar was not changed. */
export const readOnlyText = (calendarName: string) =>
  `Google calendar “${calendarName}” is read-only in NEXUS. Make this change in Google Calendar.`;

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
