import { getJson, requestJson } from '../../shared/api/http';
import {
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';

export const connectionStates = [
  'none',
  'connected',
  'needsReconnection',
] as const;
export type ConnectionState = (typeof connectionStates)[number];

export interface GoogleStatus {
  /** Whether this installation is set up to connect to Google at all. */
  configured: boolean;
  state: ConnectionState;
  accountLabel: string | null;
  lastSyncUtc: string | null;
  lastError: string | null;
  /** Changes made in NEXUS that Google does not hold yet. */
  unsentChanges: number;
}

/** A calendar of the connected account. */
export interface GoogleCalendar {
  calendarId: string;
  name: string;
  accessRole: string;
  isSelected: boolean;
  /** False once Google no longer lists it. */
  isAvailable: boolean;
  syncError: string | null;
  lastSyncUtc: string | null;
  version: string;
  canModify: boolean;
}

export const noticeKinds = [
  'editReplacedByProvider',
  'providerChangeReplaced',
  'deleteReplaced',
  'calendarUnavailable',
  'reconnectRequired',
  'writeFailed',
] as const;
export type NoticeKind = (typeof noticeKinds)[number];

/** Something the sync did that the user should know about. */
export interface Notice {
  id: string;
  kind: NoticeKind;
  /** The title of the event, or the name of the calendar, that it is about. */
  subject: string | null;
  createdUtc: string;
}

const path = '/api/v1/calendar/google';

const asBoolean = (value: unknown): boolean => {
  if (typeof value !== 'boolean') throw new Error('A flag is missing.');
  return value;
};

function parseStatus(body: unknown): GoogleStatus {
  const value = asRecord(body);
  if (typeof value.unsentChanges !== 'number') {
    throw new Error('A count is missing.');
  }
  return {
    configured: asBoolean(value.configured),
    state: asOneOf(value.state, connectionStates),
    accountLabel: asNullableString(value.accountLabel),
    lastSyncUtc: asNullableString(value.lastSyncUtc),
    lastError: asNullableString(value.lastError),
    unsentChanges: value.unsentChanges,
  };
}

function parseGoogleCalendar(body: unknown): GoogleCalendar {
  const value = asRecord(body);
  return {
    calendarId: asString(value.calendarId),
    name: asString(value.name),
    accessRole: asString(value.accessRole),
    isSelected: asBoolean(value.isSelected),
    isAvailable: asBoolean(value.isAvailable),
    syncError: asNullableString(value.syncError),
    lastSyncUtc: asNullableString(value.lastSyncUtc),
    version: asString(value.version),
    canModify: asBoolean(value.canModify),
  };
}

export function getGoogleStatus(signal?: AbortSignal) {
  return getJson(path, parseStatus, signal);
}

/** Returns the address of Google's consent page. The response also sets the cookie that binds it to this browser. */
export function startGoogleAuthorisation() {
  return requestJson('POST', `${path}/authorisations`, {
    parse: (body) => asString(asRecord(body).authorisationUrl),
  });
}

export function completeGoogleAuthorisation(code: string, state: string) {
  return requestJson('POST', `${path}/authorisations/complete`, {
    body: { code, state },
    parse: parseStatus,
  });
}

export function listGoogleCalendars(signal?: AbortSignal) {
  return getJson(
    `${path}/calendars`,
    (body) => {
      const { calendars } = asRecord(body);
      if (!Array.isArray(calendars)) throw new Error('A list is missing.');
      return calendars.map(parseGoogleCalendar);
    },
    signal,
  );
}

/** Chooses whether a calendar is shown, or whether NEXUS may change its events. */
export function selectGoogleCalendar(
  calendar: GoogleCalendar,
  change: { isSelected?: boolean; canModify?: boolean },
) {
  return requestJson(
    'PUT',
    `${path}/calendars/${encodeURIComponent(calendar.calendarId)}`,
    {
      body: { ...change, version: calendar.version },
      parse: parseGoogleCalendar,
    },
  );
}

export function syncGoogleNow() {
  return requestJson('POST', `${path}/sync`, { parse: parseStatus });
}

export function disconnectGoogle() {
  return requestJson('POST', `${path}/disconnect`, {
    body: { confirm: true },
    parse: parseStatus,
  });
}

export function listNotices(signal?: AbortSignal) {
  return getJson(
    '/api/v1/calendar/notices',
    (body) => {
      const { notices } = asRecord(body);
      if (!Array.isArray(notices)) throw new Error('A list is missing.');
      return notices.map((entry): Notice => {
        const value = asRecord(entry);
        return {
          id: asString(value.id),
          kind: asOneOf(value.kind, noticeKinds),
          subject: asNullableString(value.subject),
          createdUtc: asString(value.createdUtc),
        };
      });
    },
    signal,
  );
}

export function dismissNotice(id: string) {
  return requestJson(
    'POST',
    `/api/v1/calendar/notices/${encodeURIComponent(id)}/dismiss`,
    { parse: () => undefined },
  );
}

/** Sends again the changes to an event that Google refused, or gives them up. */
export function settleEvent(id: string, how: 'retry' | 'discard') {
  return requestJson(
    'POST',
    `/api/v1/calendar/events/${encodeURIComponent(id)}/${how}`,
    { parse: () => undefined },
  );
}
