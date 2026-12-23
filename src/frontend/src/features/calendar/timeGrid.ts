import type { CalendarItem } from './api';
import { dayMinutes, localParts, snapMinutes } from './dates';

/** The part of a timed event that falls on one day, in the viewer's zone. */
export interface Segment {
  item: CalendarItem;
  date: string;
  start: number;
  end: number;
  continuesBefore: boolean;
  continuesAfter: boolean;
}

export interface Positioned extends Segment {
  /** Where it stands among the events that overlap it. */
  column: number;
  columns: number;
}

/** A short event is drawn at least this long, so that it can be read and grabbed. */
export const minimumShownMinutes = 2 * snapMinutes;

export function segmentsOn(
  date: string,
  items: readonly CalendarItem[],
  zone: string,
): Segment[] {
  const segments: Segment[] = [];
  for (const item of items) {
    if (item.allDay) continue;
    const start = localParts(item.startUtc!, zone);
    const end = localParts(item.endUtc!, zone);
    const endsAtMidnight = end.minutes === 0 && end.date > date;
    if (start.date > date || end.date < date) continue;
    if (end.date === date && end.minutes === 0 && start.date < date) continue;
    segments.push({
      item,
      date,
      start: start.date < date ? 0 : start.minutes,
      end: end.date > date ? dayMinutes : end.minutes,
      continuesBefore: start.date < date,
      continuesAfter:
        end.date > date && !(endsAtMidnight && end.date === nextOf(date)),
    });
  }
  return segments;
}

function nextOf(date: string): string {
  const value = new Date(`${date}T00:00:00Z`);
  value.setUTCDate(value.getUTCDate() + 1);
  return value.toISOString().slice(0, 10);
}

/** Places overlapping events side by side. Events that overlap one another, directly or in a chain, share the width. */
export function sideBySide(segments: readonly Segment[]): Positioned[] {
  const shownEnd = (segment: Segment) =>
    Math.max(segment.end, segment.start + minimumShownMinutes);
  const ordered = [...segments].sort(
    (a, b) =>
      a.start - b.start ||
      shownEnd(b) - shownEnd(a) ||
      a.item.title.localeCompare(b.item.title) ||
      a.item.id.localeCompare(b.item.id),
  );

  const placed: Positioned[] = [];
  let group: Positioned[] = [];
  let ends: number[] = [];
  let groupEnd = 0;
  const close = () => {
    for (const segment of group) segment.columns = ends.length;
    placed.push(...group);
    group = [];
    ends = [];
  };

  for (const segment of ordered) {
    if (group.length > 0 && segment.start >= groupEnd) close();
    let column = ends.findIndex((end) => end <= segment.start);
    if (column < 0) column = ends.length;
    ends[column] = shownEnd(segment);
    groupEnd = Math.max(group.length > 0 ? groupEnd : 0, shownEnd(segment));
    group.push({ ...segment, column, columns: 1 });
  }
  close();
  return placed;
}
