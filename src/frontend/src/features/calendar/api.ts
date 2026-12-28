import { getJson, requestJson } from '../../shared/api/http';
import {
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';

export const calendarKinds = [
  'personal',
  'tasks',
  'projects',
  'google',
] as const;
export type CalendarKind = (typeof calendarKinds)[number];

export const colourKeys = [
  'blue',
  'teal',
  'violet',
  'rose',
  'amber',
  'green',
  'slate',
  'orange',
] as const;
export type ColourKey = (typeof colourKeys)[number];

export interface NexusCalendar {
  id: string;
  kind: CalendarKind;
  name: string;
  colourKey: ColourKey;
  isVisible: boolean;
  sortOrder: number;
  version: string;
  /** False for a calendar of a connected account that was not chosen to be shown. */
  isSelected: boolean;
  /** For a calendar of a connected account: whether NEXUS may change its events. */
  canModify: boolean;
}

export const origins = ['nexus', 'google'] as const;
export type Origin = (typeof origins)[number];

/** Whether a change to a provider's event has reached it. */
export const sendStates = ['sent', 'pending', 'failed'] as const;
export type SendState = (typeof sendStates)[number];

export const frequencies = ['daily', 'weekly', 'monthly', 'yearly'] as const;
export type Frequency = (typeof frequencies)[number];

export const weekdays = ['mo', 'tu', 'we', 'th', 'fr', 'sa', 'su'] as const;
export type Weekday = (typeof weekdays)[number];

export const monthlyModes = [
  'dayOfMonth',
  'nthWeekday',
  'lastWeekday',
] as const;
export type MonthlyMode = (typeof monthlyModes)[number];

/** The rule of a series. The days a monthly or yearly rule uses come from the date the series starts on. */
export interface Recurrence {
  frequency: Frequency;
  interval: number;
  weekdays: Weekday[];
  monthlyMode: MonthlyMode | null;
  /** The last day an occurrence may start on. Null never ends. */
  until: string | null;
}

/** A rule as it is sent. A number of occurrences is turned into an end date by the server. */
export interface RecurrenceInput {
  frequency: Frequency;
  interval: number;
  weekdays: Weekday[];
  monthlyMode: MonthlyMode | null;
  ends: 'never' | 'onDate' | 'after';
  until: string | null;
  count: number | null;
}

export const scopes = ['occurrence', 'following', 'series'] as const;
export type Scope = (typeof scopes)[number];

/** Which occurrences of a series a change is for. */
export interface EditTarget {
  scope: Scope;
  occurrenceStart: string;
}

export const itemKinds = ['event', 'task', 'project'] as const;
export type ItemKind = (typeof itemKinds)[number];

/** One thing on the calendar. `id` identifies the event, task or project that `kind` names. */
export interface CalendarItem {
  kind: ItemKind;
  id: string;
  calendarId: string;
  title: string;
  allDay: boolean;
  /** For all-day entries. The end is the day after the last day. */
  startDate: string | null;
  endDate: string | null;
  /** For timed events. */
  startUtc: string | null;
  endUtc: string | null;
  timeZoneId: string | null;
  version: string;
  key: string | null;
  status: string | null;
  completed: boolean;
  overdue: boolean;
  archived: boolean;
  isRecurring: boolean;
  /** An occurrence that was changed on its own. */
  isException: boolean;
  /** The key that names this occurrence of its series. */
  occurrenceStart: string | null;
  origin: Origin;
  /** Whether NEXUS can change it. */
  editable: boolean;
  sync: SendState;
}

export interface CalendarItems {
  items: CalendarItem[];
  truncated: boolean;
}

export interface CalendarEvent {
  id: string;
  calendarId: string;
  title: string;
  description: string | null;
  location: string | null;
  allDay: boolean;
  startDate: string | null;
  endDate: string | null;
  startLocal: string | null;
  endLocal: string | null;
  timeZoneId: string | null;
  startUtc: string | null;
  endUtc: string | null;
  version: string;
  warnings: string[];
  isRecurring: boolean;
  occurrenceStart: string | null;
  recurrence: Recurrence | null;
  origin: Origin;
  /** The provider's page for a mirrored event. */
  webLink: string | null;
  /** How many guests Google says it has. Who they are is not kept. */
  guestCount: number;
  sync: SendState;
  /** Why Google refused a change. */
  syncError: string | null;
}

/**
 * An occurrence that was changed or deleted on its own, and that a change to its series would reset: its own changes
 * would be lost, or, when it was deleted, it would be back.
 */
export interface ResetOccurrence {
  occurrenceStart: string;
  title: string;
  deleted: boolean;
}

/** When an event happens, as it is sent: dates with an exclusive end, or wall-clock times in a zone. */
export interface ScheduleInput {
  startDate?: string;
  endDate?: string;
  startLocal?: string;
  endLocal?: string;
  timeZoneId?: string;
}

export interface EventInput extends ScheduleInput {
  title: string;
  description: string | null;
  location: string | null;
  allDay: boolean;
  recurrence?: RecurrenceInput;
}

export interface CalendarPreferences {
  theme: string;
  accent: string;
  isSaved: boolean;
  timeZoneId: string | null;
}

const asBoolean = (value: unknown): boolean => {
  if (typeof value !== 'boolean') throw new Error('A flag is missing.');
  return value;
};

const asList = (value: unknown): unknown[] => {
  if (!Array.isArray(value)) throw new Error('A list is missing.');
  return value;
};

export function parseCalendar(body: unknown): NexusCalendar {
  const value = asRecord(body);
  if (typeof value.sortOrder !== 'number') {
    throw new Error('A position is missing.');
  }
  return {
    id: asString(value.id),
    kind: asOneOf(value.kind, calendarKinds),
    name: asString(value.name),
    colourKey: asOneOf(value.colourKey, colourKeys),
    isVisible: asBoolean(value.isVisible),
    sortOrder: value.sortOrder,
    version: asString(value.version),
    isSelected: asBoolean(value.isSelected),
    canModify: asBoolean(value.canModify),
  };
}

export function parseItem(body: unknown): CalendarItem {
  const value = asRecord(body);
  return {
    kind: asOneOf(value.kind, itemKinds),
    id: asString(value.id),
    calendarId: asString(value.calendarId),
    title: asString(value.title),
    allDay: asBoolean(value.allDay),
    startDate: asNullableString(value.startDate),
    endDate: asNullableString(value.endDate),
    startUtc: asNullableString(value.startUtc),
    endUtc: asNullableString(value.endUtc),
    timeZoneId: asNullableString(value.timeZoneId),
    version: asString(value.version),
    key: asNullableString(value.key),
    status: asNullableString(value.status),
    completed: asBoolean(value.completed),
    overdue: asBoolean(value.overdue),
    archived: asBoolean(value.archived),
    isRecurring: asBoolean(value.isRecurring),
    isException: asBoolean(value.isException),
    occurrenceStart: asNullableString(value.occurrenceStart),
    origin: asOneOf(value.origin, origins),
    editable: asBoolean(value.editable),
    sync: asOneOf(value.sync, sendStates),
  };
}

function parseRecurrence(body: unknown): Recurrence {
  const value = asRecord(body);
  if (typeof value.interval !== 'number') {
    throw new Error('An interval is missing.');
  }
  return {
    frequency: asOneOf(value.frequency, frequencies),
    interval: value.interval,
    weekdays: asList(value.weekdays).map((day) => asOneOf(day, weekdays)),
    monthlyMode:
      value.monthlyMode === null
        ? null
        : asOneOf(value.monthlyMode, monthlyModes),
    until: asNullableString(value.until),
  };
}

export function parseEvent(body: unknown): CalendarEvent {
  const value = asRecord(body);
  if (typeof value.guestCount !== 'number') {
    throw new Error('A count is missing.');
  }
  return {
    id: asString(value.id),
    calendarId: asString(value.calendarId),
    title: asString(value.title),
    description: asNullableString(value.description),
    location: asNullableString(value.location),
    allDay: asBoolean(value.allDay),
    startDate: asNullableString(value.startDate),
    endDate: asNullableString(value.endDate),
    startLocal: asNullableString(value.startLocal),
    endLocal: asNullableString(value.endLocal),
    timeZoneId: asNullableString(value.timeZoneId),
    startUtc: asNullableString(value.startUtc),
    endUtc: asNullableString(value.endUtc),
    version: asString(value.version),
    warnings: asList(value.warnings).map(asString),
    isRecurring: asBoolean(value.isRecurring),
    occurrenceStart: asNullableString(value.occurrenceStart),
    recurrence:
      value.recurrence === null ? null : parseRecurrence(value.recurrence),
    origin: asOneOf(value.origin, origins),
    webLink: asNullableString(value.webLink),
    guestCount: value.guestCount,
    sync: asOneOf(value.sync, sendStates),
    syncError: asNullableString(value.syncError),
  };
}

function parsePreview(body: unknown): ResetOccurrence[] {
  return asList(asRecord(body).reset).map((entry) => {
    const value = asRecord(entry);
    return {
      occurrenceStart: asString(value.occurrenceStart),
      title: asString(value.title),
      deleted: asBoolean(value.deleted),
    };
  });
}

function parsePreferences(body: unknown): CalendarPreferences {
  const value = asRecord(body);
  return {
    theme: asString(value.theme),
    accent: asString(value.accent),
    isSaved: asBoolean(value.isSaved),
    timeZoneId: asNullableString(value.timeZoneId ?? null),
  };
}

const eventPath = (id: string) =>
  `/api/v1/calendar/events/${encodeURIComponent(id)}`;

export function listCalendars(signal?: AbortSignal) {
  return getJson(
    '/api/v1/calendars',
    (body) => asList(asRecord(body).calendars).map(parseCalendar),
    signal,
  );
}

export function updateCalendar(calendar: NexusCalendar) {
  const { id, isVisible, colourKey, sortOrder, version } = calendar;
  return requestJson('PUT', `/api/v1/calendars/${encodeURIComponent(id)}`, {
    body: { isVisible, colourKey, sortOrder, version },
    parse: parseCalendar,
  });
}

export function listItems(from: string, to: string, signal?: AbortSignal) {
  const query = new URLSearchParams({ from, to });
  return getJson(
    `/api/v1/calendar/items?${query}`,
    (body): CalendarItems => {
      const value = asRecord(body);
      return {
        items: asList(value.items).map(parseItem),
        truncated: asBoolean(value.truncated),
      };
    },
    signal,
  );
}

const withQuery = (path: string, values: Record<string, string>) => {
  const query = new URLSearchParams(values).toString();
  return query === '' ? path : `${path}?${query}`;
};

const targetQuery = (target: EditTarget | undefined): Record<string, string> =>
  target
    ? { scope: target.scope, occurrenceStart: target.occurrenceStart }
    : {};

/** One event, or one occurrence of a series. */
export function getEvent(
  id: string,
  occurrenceStart?: string | null,
  signal?: AbortSignal,
) {
  return getJson(
    withQuery(eventPath(id), occurrenceStart ? { occurrenceStart } : {}),
    parseEvent,
    signal,
  );
}

export function createEvent(calendarId: string, input: EventInput) {
  return requestJson('POST', '/api/v1/calendar/events', {
    body: { calendarId, ...input },
    parse: parseEvent,
  });
}

export function updateEvent(
  id: string,
  input: EventInput,
  version: string,
  target?: EditTarget,
) {
  return requestJson('PUT', withQuery(eventPath(id), targetQuery(target)), {
    body: { ...input, version },
    parse: parseEvent,
  });
}

export function rescheduleEvent(
  id: string,
  schedule: ScheduleInput,
  version: string,
  target?: EditTarget,
) {
  return requestJson(
    'POST',
    withQuery(`${eventPath(id)}/reschedule`, targetQuery(target)),
    { body: { ...schedule, version }, parse: parseEvent },
  );
}

const previewQuery = (target: EditTarget) => ({
  ...targetQuery(target),
  preview: 'true',
});

/** What saving a change to a series would reset. Nothing is saved. */
export function previewUpdate(
  id: string,
  input: EventInput,
  version: string,
  target: EditTarget,
) {
  return requestJson('PUT', withQuery(eventPath(id), previewQuery(target)), {
    body: { ...input, version },
    parse: parsePreview,
  });
}

/** What a move or resize of a series would reset. Nothing is saved. */
export function previewReschedule(
  id: string,
  schedule: ScheduleInput,
  version: string,
  target: EditTarget,
) {
  return requestJson(
    'POST',
    withQuery(`${eventPath(id)}/reschedule`, previewQuery(target)),
    { body: { ...schedule, version }, parse: parsePreview },
  );
}

export function deleteEvent(id: string, version: string, target?: EditTarget) {
  return requestJson(
    'DELETE',
    withQuery(eventPath(id), { version, ...targetQuery(target) }),
    { parse: () => undefined },
  );
}

const versionOf = (body: unknown) => asString(asRecord(body).version);

/** Changes only a task's due date. Returns the task's new version. */
export function setTaskDueDate(id: string, dueDate: string, version: string) {
  return requestJson(
    'POST',
    `/api/v1/tasks/${encodeURIComponent(id)}/due-date`,
    { body: { dueDate, version }, parse: versionOf },
  );
}

/** Changes only a project's target date. Returns the project's new version. */
export function setProjectTargetDate(
  id: string,
  targetDate: string,
  version: string,
) {
  return requestJson(
    'POST',
    `/api/v1/projects/${encodeURIComponent(id)}/target-date`,
    { body: { targetDate, version }, parse: versionOf },
  );
}

export function getPreferences(signal?: AbortSignal) {
  return getJson('/api/v1/me/preferences', parsePreferences, signal);
}

/** Saves the time zone. The appearance goes with it, because the preferences are saved as one. */
export function saveTimeZone(
  appearance: { theme: string; accent: string },
  timeZoneId: string,
) {
  return requestJson('PUT', '/api/v1/me/preferences', {
    body: {
      theme: appearance.theme,
      accent: appearance.accent,
      timeZoneId,
    },
    parse: parsePreferences,
  });
}
