import type { CalendarItem, NexusCalendar } from './api';
import { fullDate, localParts, shortDate, timeText } from './dates';
import { spanOf } from './month';

/** The record an entry comes from: for an occurrence, its series. */
export const recordKey = (item: Pick<CalendarItem, 'kind' | 'id'>) =>
  `${item.kind}:${item.id}`;

/** One entry on the calendar: each occurrence of a series is its own. */
export const entryKey = (
  item: Pick<CalendarItem, 'kind' | 'id' | 'occurrenceStart'>,
) =>
  item.occurrenceStart
    ? `${recordKey(item)}@${item.occurrenceStart}`
    : recordKey(item);

/** When an entry happens, in the viewer's zone: "09:00 to 09:30", "all day", or across days. */
export function timeRange(item: CalendarItem, zone: string): string {
  if (item.allDay) {
    const span = spanOf(item, zone);
    return span.first === span.last
      ? 'all day'
      : `all day, ${shortDate(span.first)} to ${shortDate(span.last)}`;
  }
  const start = localParts(item.startUtc!, zone);
  const end = localParts(item.endUtc!, zone);
  return start.date === end.date
    ? `${timeText(start.minutes)} to ${timeText(end.minutes)}`
    : `${shortDate(start.date)} ${timeText(start.minutes)} to ${shortDate(end.date)} ${timeText(end.minutes)}`;
}

/** What an entry says on screen. */
export function entryLabel(
  item: CalendarItem,
  zone: string,
  showTime: boolean,
): { time: string | null; title: string } {
  return {
    time:
      showTime && !item.allDay
        ? timeText(localParts(item.startUtc!, zone).minutes)
        : null,
    title:
      item.kind === 'task'
        ? `${item.key} ${item.title}`
        : item.kind === 'project'
          ? `Deadline: ${item.title}`
          : item.title,
  };
}

/**
 * The full name of an entry, so that nothing is told by colour or position alone. It begins with what is on screen,
 * so that a voice command that reads the screen finds it.
 */
export function entryName(
  visible: { time: string | null; title: string },
  item: CalendarItem,
  date: string,
  zone: string,
  calendar: NexusCalendar,
): string {
  const kind =
    item.kind === 'task'
      ? `task ${item.key}`
      : item.kind === 'project'
        ? 'project deadline'
        : item.origin === 'google'
          ? 'Google event'
          : null;
  return [
    [visible.time, visible.title].filter(Boolean).join(' '),
    fullDate(date),
    timeRange(item, zone),
    kind,
    item.isRecurring ? 'repeats' : null,
    item.completed ? 'done' : null,
    item.overdue ? 'overdue' : null,
    item.status === 'blocked' ? 'blocked' : null,
    item.archived ? 'archived' : null,
    item.editable ? null : 'read only',
    item.sync === 'pending' ? 'sending to Google' : null,
    item.sync === 'failed' ? 'not sent to Google' : null,
    calendar.name,
  ]
    .filter(Boolean)
    .join(', ');
}
