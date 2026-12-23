import { registerSignOutGuard } from '../../shared/signOutGuards';
import { isDate, views, type View } from './dates';

/*
 * What the calendar keeps in this browser, under the account's identifier so that one user never sees another's: the
 * view and date last looked at, whether archived projects are shown, and the calendar last chosen in the editor. It is
 * removed on sign-out. Every access is guarded: storage can be full, blocked or edited by hand.
 */

export interface CalendarMemory {
  view: View | null;
  date: string | null;
  showArchived: boolean;
  calendarId: string | null;
}

const key = (accountId: string) => `nexus.calendar.${accountId}`;

export function loadMemory(accountId: string): CalendarMemory {
  let value: Partial<CalendarMemory> | null = null;
  try {
    value = JSON.parse(
      window.localStorage.getItem(key(accountId)) ?? 'null',
    ) as Partial<CalendarMemory> | null;
  } catch {
    // Nothing usable is stored.
  }
  return {
    view: views.includes(value?.view as View) ? (value!.view as View) : null,
    date:
      typeof value?.date === 'string' && isDate(value.date) ? value.date : null,
    showArchived: value?.showArchived === true,
    calendarId: typeof value?.calendarId === 'string' ? value.calendarId : null,
  };
}

export function remember(accountId: string, change: Partial<CalendarMemory>) {
  try {
    window.localStorage.setItem(
      key(accountId),
      JSON.stringify({ ...loadMemory(accountId), ...change }),
    );
  } catch {
    // The calendar works without it.
  }
}

registerSignOutGuard({
  beforeSignOut: () => Promise.resolve(false),
  signedOut: (accountId) => {
    try {
      window.localStorage.removeItem(key(accountId));
    } catch {
      // Storage that cannot be written holds nothing of this session.
    }
  },
  accountChanged: () => {},
});
