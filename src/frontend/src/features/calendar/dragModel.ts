import type { CalendarItem, EditTarget, ScheduleInput } from './api';
import {
  addDays,
  dateMaximum,
  dateMinimum,
  daysBetween,
  localDateTime,
  localParts,
  zonedInstant,
} from './dates';

/*
 * What a move or a resize means for each kind of entry, whether it comes from a drag or from the keyboard. Nothing
 * here touches the page or the API.
 */

/** Where an entry is moved to: a day of the month, the all-day row, or the time grid. */
export type Surface = 'day' | 'allDay' | 'time';

export interface Movement {
  surface: Surface;
  days: number;
  /** Only the time grid moves an entry by minutes. */
  minutes: number;
}

export type Change =
  | {
      type: 'event';
      schedule: ScheduleInput;
      item: CalendarItem;
      /** Which occurrences of a series the change is for. */
      target?: EditTarget;
    }
  | { type: 'date'; date: string; item: CalendarItem };

export type Outcome = { change: Change } | { refused: string } | null;

export const refusals = {
  taskTime: 'A task has a due date and no time. Drop it on a day.',
  projectTime: 'A project has a target date and no time. Drop it on a day.',
  allDayTime:
    'Dragging does not give an all-day event a time. Edit the event instead.',
  timedAllDay:
    'Dragging does not make an event all-day. Edit the event instead.',
  end: 'The end must be after the start.',
  range: 'That date is outside the range the calendar supports.',
  noResize: 'Only events can be made longer or shorter.',
} as const;

const inRange = (date: string) => date >= dateMinimum && date <= dateMaximum;

/** The wall-clock text of an instant in the zone of its event. */
function inZone(instant: number, zone: string): string {
  const local = localParts(new Date(instant), zone);
  return localDateTime(local.date, local.minutes);
}

function timedChange(item: CalendarItem, start: number, end: number): Outcome {
  const zone = item.timeZoneId!;
  const startLocal = inZone(start, zone);
  const endLocal = inZone(end, zone);
  if (!inRange(startLocal.slice(0, 10)) || !inRange(endLocal.slice(0, 10))) {
    return { refused: refusals.range };
  }
  return {
    change: {
      type: 'event',
      item: {
        ...item,
        startUtc: new Date(start).toISOString(),
        endUtc: new Date(end).toISOString(),
      },
      schedule: { startLocal, endLocal, timeZoneId: zone },
    },
  };
}

function allDayChange(
  item: CalendarItem,
  startDate: string,
  endDate: string,
): Outcome {
  if (!inRange(startDate) || !inRange(addDays(endDate, -1))) {
    return { refused: refusals.range };
  }
  return {
    change: {
      type: 'event',
      item: { ...item, startDate, endDate },
      schedule: { startDate, endDate },
    },
  };
}

/** A move by days, and in the time grid by minutes, as the viewer sees it. A timed event keeps its length. */
export function moveEntry(
  item: CalendarItem,
  movement: Movement,
  viewerZone: string,
): Outcome {
  const { surface, days } = movement;
  const minutes = surface === 'time' ? movement.minutes : 0;

  if (item.kind !== 'event') {
    if (surface === 'time') {
      return {
        refused:
          item.kind === 'task' ? refusals.taskTime : refusals.projectTime,
      };
    }
    if (days === 0) return null;
    const date = addDays(item.startDate!, days);
    if (!inRange(date)) return { refused: refusals.range };
    return {
      change: {
        type: 'date',
        date,
        item: { ...item, startDate: date, endDate: addDays(date, 1) },
      },
    };
  }

  if (item.allDay) {
    if (surface === 'time') return { refused: refusals.allDayTime };
    if (days === 0) return null;
    return allDayChange(
      item,
      addDays(item.startDate!, days),
      addDays(item.endDate!, days),
    );
  }

  if (surface === 'allDay') return { refused: refusals.timedAllDay };
  if (days === 0 && minutes === 0) return null;
  const start = Date.parse(item.startUtc!);
  const length = Date.parse(item.endUtc!) - start;
  const local = localParts(item.startUtc!, viewerZone);
  const moved = zonedInstant(
    addDays(local.date, days),
    local.minutes + minutes,
    viewerZone,
  ).instant.getTime();
  return timedChange(item, moved, moved + length);
}

/** A change of where an event ends: by minutes for a timed event, and by days for an all-day one. */
export function resizeEntry(
  item: CalendarItem,
  change: { days: number; minutes: number },
): Outcome {
  if (item.kind !== 'event') return { refused: refusals.noResize };

  if (item.allDay) {
    if (change.days === 0) return null;
    const endDate = addDays(item.endDate!, change.days);
    if (daysBetween(item.startDate!, endDate) < 1) {
      return { refused: refusals.end };
    }
    return allDayChange(item, item.startDate!, endDate);
  }

  if (change.minutes === 0) return null;
  const start = Date.parse(item.startUtc!);
  const end = Date.parse(item.endUtc!) + change.minutes * 60_000;
  if (end <= start) return { refused: refusals.end };
  return timedChange(item, start, end);
}
