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
}

const path = '/api/v1/calendar/google';

const asBoolean = (value: unknown): boolean => {
  if (typeof value !== 'boolean') throw new Error('A flag is missing.');
  return value;
};

function parseStatus(body: unknown): GoogleStatus {
  const value = asRecord(body);
  return {
    configured: asBoolean(value.configured),
    state: asOneOf(value.state, connectionStates),
    accountLabel: asNullableString(value.accountLabel),
    lastSyncUtc: asNullableString(value.lastSyncUtc),
    lastError: asNullableString(value.lastError),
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

export function selectGoogleCalendar(
  calendar: GoogleCalendar,
  isSelected: boolean,
) {
  return requestJson(
    'PUT',
    `${path}/calendars/${encodeURIComponent(calendar.calendarId)}`,
    {
      body: { isSelected, version: calendar.version },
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
