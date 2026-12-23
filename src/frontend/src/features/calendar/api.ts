import { getJson, requestJson } from '../../shared/api/http';
import {
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';

export const calendarKinds = ['personal', 'tasks', 'projects'] as const;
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
  };
}

export function parseEvent(body: unknown): CalendarEvent {
  const value = asRecord(body);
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
  };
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

export function getEvent(id: string, signal?: AbortSignal) {
  return getJson(eventPath(id), parseEvent, signal);
}

export function createEvent(calendarId: string, input: EventInput) {
  return requestJson('POST', '/api/v1/calendar/events', {
    body: { calendarId, ...input },
    parse: parseEvent,
  });
}

export function updateEvent(id: string, input: EventInput, version: string) {
  return requestJson('PUT', eventPath(id), {
    body: { ...input, version },
    parse: parseEvent,
  });
}

export function rescheduleEvent(
  id: string,
  schedule: ScheduleInput,
  version: string,
) {
  return requestJson('POST', `${eventPath(id)}/reschedule`, {
    body: { ...schedule, version },
    parse: parseEvent,
  });
}

export function deleteEvent(id: string, version: string) {
  const query = new URLSearchParams({ version });
  return requestJson('DELETE', `${eventPath(id)}?${query}`, {
    parse: () => undefined,
  });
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
