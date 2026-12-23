import type { CalendarItem } from './api';
import { addDays, daysBetween, localParts } from './dates';

/** The days an entry covers in the viewer's zone, the last one included, and when it starts if it is timed. */
export interface Span {
  first: string;
  last: string;
  startMinutes: number | null;
}

export function spanOf(item: CalendarItem, zone: string): Span {
  if (item.allDay) {
    return {
      first: item.startDate!,
      last: addDays(item.endDate!, -1),
      startMinutes: null,
    };
  }
  const start = localParts(item.startUtc!, zone);
  // An event that ends at midnight does not cover the day that starts then. One from Google can have no length.
  const end = Math.max(
    Date.parse(item.endUtc!) - 1,
    Date.parse(item.startUtc!),
  );
  const last = localParts(new Date(end), zone);
  return { first: start.date, last: last.date, startMinutes: start.minutes };
}

export interface Placed {
  item: CalendarItem;
  span: Span;
  /** The first day of this row that the entry is on, where its title is written. */
  starts: boolean;
  continuesBefore: boolean;
  continuesAfter: boolean;
}

export interface DayCell {
  date: string;
  /** Entries by lane, so that an entry over several days stays on one line. A gap is null. */
  lanes: (Placed | null)[];
  /** How many entries are on the day but not shown. */
  hidden: number;
  total: number;
}

/**
 * Places the entries of one row of days in lanes: first those that are all-day or cover several days, then timed
 * entries by their start. Lanes from `maxLanes` on are not shown.
 */
export function layoutRow(
  days: readonly string[],
  items: readonly CalendarItem[],
  zone: string,
  maxLanes = Number.POSITIVE_INFINITY,
): DayCell[] {
  const first = days[0]!;
  const last = days[days.length - 1]!;
  const placed = items
    .map((item) => ({ item, span: spanOf(item, zone) }))
    .filter(({ span }) => span.first <= last && span.last >= first);
  const bar = ({ item, span }: (typeof placed)[number]) =>
    item.allDay || span.first !== span.last;
  placed.sort(
    (a, b) =>
      Number(bar(b)) - Number(bar(a)) ||
      a.span.first.localeCompare(b.span.first) ||
      (bar(a)
        ? b.span.last.localeCompare(a.span.last)
        : a.span.startMinutes! - b.span.startMinutes!) ||
      a.item.title.localeCompare(b.item.title) ||
      a.item.id.localeCompare(b.item.id),
  );

  const columns: (Placed | null | undefined)[][] = days.map(() => []);
  for (const entry of placed) {
    const from = Math.max(daysBetween(first, entry.span.first), 0);
    const to = Math.min(daysBetween(first, entry.span.last), days.length - 1);
    let lane = 0;
    while (columns.slice(from, to + 1).some((column) => column[lane])) {
      lane += 1;
    }
    for (let index = from; index <= to; index += 1) {
      columns[index]![lane] = {
        ...entry,
        starts: index === from,
        continuesBefore: entry.span.first < days[index]!,
        continuesAfter: entry.span.last > days[index]!,
      };
    }
  }

  return days.map((date, index) => {
    const column = columns[index]!;
    const total = column.filter(Boolean).length;
    const length = Math.min(column.length, maxLanes);
    const lanes = Array.from({ length }, (_, lane) => column[lane] ?? null);
    return {
      date,
      lanes,
      hidden: total - lanes.filter(Boolean).length,
      total,
    };
  });
}
