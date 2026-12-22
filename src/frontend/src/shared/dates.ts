/**
 * Due dates are calendar dates with no time and no time zone, written `YYYY-MM-DD`. Nothing here converts one to an
 * instant in the local zone, so a date is never shown a day early or late.
 */

/** Today on this device, from the local date parts. Never from `toISOString()`, which is the date in UTC. */
export function localToday(now: Date = new Date()): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

const dayFormat: Intl.DateTimeFormatOptions = {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
};

/** A date-only value in words. It is read and written in UTC, so the day cannot shift. */
export function formatDate(date: string): string {
  return new Intl.DateTimeFormat(undefined, {
    ...dayFormat,
    timeZone: 'UTC',
  }).format(new Date(`${date}T00:00:00Z`));
}

/** The local day of an instant, such as when a record was updated. */
export function formatInstant(instant: string): string {
  return new Intl.DateTimeFormat(undefined, dayFormat).format(
    new Date(instant),
  );
}

export type DueState = 'overdue' | 'today' | null;

/** A completed task is never overdue. */
export function dueState(
  dueDate: string | null,
  today: string,
  completed: boolean,
): DueState {
  if (dueDate === null || completed) return null;
  if (dueDate === today) return 'today';
  return dueDate < today ? 'overdue' : null;
}

/** The local day and time of an instant, such as when something happened. */
export function formatDateTime(instant: string): string {
  return new Intl.DateTimeFormat(undefined, {
    ...dayFormat,
    hour: '2-digit',
    minute: '2-digit',
  }).format(new Date(instant));
}
