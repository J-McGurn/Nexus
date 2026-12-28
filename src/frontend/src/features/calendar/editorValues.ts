import type { CalendarEvent } from './api';
import { addDays, dayMinutes, timeText } from './dates';
import {
  noRepeat,
  valuesOfRecurrence,
  type RecurrenceValues,
} from './recurrenceValues';

/** What the event editor's fields hold. */
export interface EventValues {
  title: string;
  calendarId: string;
  allDay: boolean;
  startDate: string;
  startTime: string;
  /** The last day, for an all-day event: the form shows no exclusive end. */
  endDate: string;
  endTime: string;
  timeZoneId: string;
  location: string;
  description: string;
  recurrence: RecurrenceValues;
}

/** What the editor was opened for. */
export type EditorTarget =
  | { mode: 'create'; values: EventValues }
  | { mode: 'edit'; event: CalendarEvent };

export function valuesOfEvent(
  event: CalendarEvent,
  userZone: string,
): EventValues {
  const shared = {
    title: event.title,
    calendarId: event.calendarId,
    allDay: event.allDay,
    location: event.location ?? '',
    description: event.description ?? '',
    recurrence: valuesOfRecurrence(
      event.recurrence,
      event.allDay ? event.startDate! : event.startLocal!.slice(0, 10),
    ),
  };
  return event.allDay
    ? {
        ...shared,
        startDate: event.startDate!,
        startTime: '09:00',
        endDate: addDays(event.endDate!, -1),
        endTime: '10:00',
        timeZoneId: userZone,
      }
    : {
        ...shared,
        startDate: event.startLocal!.slice(0, 10),
        startTime: event.startLocal!.slice(11, 16),
        endDate: event.endLocal!.slice(0, 10),
        endTime: event.endLocal!.slice(11, 16),
        timeZoneId: event.timeZoneId!,
      };
}

/** A new event starting at a time of day and lasting an hour, or lasting one day. */
export function newValues(
  calendarId: string,
  zone: string,
  date: string,
  minutes: number,
  allDay: boolean,
): EventValues {
  const end = minutes + 60;
  return {
    title: '',
    calendarId,
    allDay,
    startDate: date,
    startTime: timeText(minutes),
    endDate: allDay ? date : addDays(date, Math.floor(end / dayMinutes)),
    endTime: timeText(end % dayMinutes),
    timeZoneId: zone,
    location: '',
    description: '',
    recurrence: noRepeat(date),
  };
}
