/*
 * Calendar arithmetic. A date is `YYYY-MM-DD` text and is only ever calculated with in UTC, so that it cannot shift by
 * a day. A time of day is a number of minutes from midnight. Instants are turned into a date and a time in a named
 * IANA zone, and back, with the browser's own time zone data, following the same rules as the server.
 */

export const views = ['month', 'week', 'day'] as const;
export type View = (typeof views)[number];

export const dayMinutes = 24 * 60;
export const snapMinutes = 15;
export const dateMinimum = '2000-01-01';
export const dateMaximum = '2100-12-31';

const utc = (date: string) => new Date(`${date}T00:00:00Z`);
const text = (value: Date) => value.toISOString().slice(0, 10);
const pad = (value: number) => String(value).padStart(2, '0');

export function isDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const parsed = utc(value);
  return !Number.isNaN(parsed.getTime()) && text(parsed) === value;
}

export function addDays(date: string, days: number): string {
  const value = utc(date);
  value.setUTCDate(value.getUTCDate() + days);
  return text(value);
}

export function daysBetween(from: string, to: string): number {
  return Math.round((utc(to).getTime() - utc(from).getTime()) / 86_400_000);
}

/** 0 for Monday to 6 for Sunday: the week starts on Monday. */
export function weekday(date: string): number {
  return (utc(date).getUTCDay() + 6) % 7;
}

export function startOfWeek(date: string): string {
  return addDays(date, -weekday(date));
}

export function startOfMonth(date: string): string {
  return `${date.slice(0, 7)}-01`;
}

/** The same day some months on, or the last day of that month when it is shorter. */
export function addMonths(date: string, months: number): string {
  const [year, month, day] = date.split('-').map(Number) as [
    number,
    number,
    number,
  ];
  const last = new Date(Date.UTC(year, month - 1 + months + 1, 0));
  return `${last.getUTCFullYear()}-${pad(last.getUTCMonth() + 1)}-${pad(Math.min(day, last.getUTCDate()))}`;
}

/** The days a view shows. A month is always six weeks, so that the layout does not jump. */
export function periodDays(view: View, date: string): string[] {
  const [first, count] =
    view === 'month'
      ? [startOfWeek(startOfMonth(date)), 42]
      : view === 'week'
        ? [startOfWeek(date), 7]
        : [date, 1];
  return Array.from({ length: count }, (_, index) => addDays(first, index));
}

export function shiftPeriod(view: View, date: string, direction: 1 | -1) {
  if (view === 'month') return addMonths(date, direction);
  return addDays(date, direction * (view === 'week' ? 7 : 1));
}

function format(options: Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat(undefined, { ...options, timeZone: 'UTC' });
}

/** "Wednesday 23 December 2026", as the browser's locale writes it. */
export function fullDate(date: string): string {
  return format({
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).format(utc(date));
}

export function shortDate(date: string): string {
  return format({ day: 'numeric', month: 'short', year: 'numeric' }).format(
    utc(date),
  );
}

export function weekdayName(date: string): string {
  return format({ weekday: 'short' }).format(utc(date));
}

export function periodHeading(view: View, date: string): string {
  if (view === 'day') return fullDate(date);
  if (view === 'month') {
    return format({ month: 'long', year: 'numeric' }).format(utc(date));
  }
  const first = startOfWeek(date);
  return format({
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).formatRange(utc(first), utc(addDays(first, 6)));
}

export function timeText(minutes: number): string {
  return `${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`;
}

export function parseTime(value: string): number | null {
  const match = /^(\d{2}):(\d{2})/.exec(value);
  if (!match) return null;
  const minutes = Number(match[1]) * 60 + Number(match[2]);
  return minutes < dayMinutes ? minutes : null;
}

/** As the API writes a wall-clock time. */
export function localDateTime(date: string, minutes: number): string {
  return `${date}T${timeText(minutes)}`;
}

export interface LocalTime {
  date: string;
  minutes: number;
}

const zoneFormats = new Map<string, Intl.DateTimeFormat>();

function zoneFormat(zone: string): Intl.DateTimeFormat {
  let found = zoneFormats.get(zone);
  if (!found) {
    found = new Intl.DateTimeFormat('en-GB', {
      timeZone: zone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23',
    });
    zoneFormats.set(zone, found);
  }
  return found;
}

/** The date and time of day that an instant has in a zone. */
export function localParts(instant: Date | string, zone: string): LocalTime {
  const parts = Object.fromEntries(
    zoneFormat(zone)
      .formatToParts(new Date(instant))
      .map((part) => [part.type, part.value]),
  );
  return {
    date: `${parts.year}-${parts.month}-${parts.day}`,
    minutes: Number(parts.hour) * 60 + Number(parts.minute),
  };
}

export type ClockKind = 'exact' | 'skipped' | 'repeated';

/**
 * The instant that a date and time name in a zone. A time the clocks skip is moved on by the gap, and a time that
 * happens twice is the first of the two. The time of day may run over into another day.
 */
export function zonedInstant(
  date: string,
  minutes: number,
  zone: string,
): { instant: Date; kind: ClockKind } {
  const wall = utc(date).getTime() + minutes * 60_000;
  const offsetAt = (instant: number) => {
    const local = localParts(new Date(instant), zone);
    return utc(local.date).getTime() + local.minutes * 60_000 - instant;
  };
  const before = offsetAt(wall - 86_400_000);
  const after = offsetAt(wall + 86_400_000);
  const found = [...new Set([before, after])]
    .map((offset) => wall - offset)
    .filter((instant) => offsetAt(instant) === wall - instant)
    .sort((a, b) => a - b);
  if (found.length === 0) {
    // The clocks went forward over it: read it with the offset from before, which moves it on.
    return { instant: new Date(wall - before), kind: 'skipped' };
  }
  return {
    instant: new Date(found[0]!),
    kind: found.length > 1 ? 'repeated' : 'exact',
  };
}

/** The instants from the start of the first day a view shows to the end of the last, in a zone. */
export function periodRange(view: View, date: string, zone: string) {
  const days = periodDays(view, date);
  const at = (day: string) =>
    zonedInstant(day, 0, zone).instant.toISOString().replace('.000Z', 'Z');
  return { from: at(days[0]!), to: at(addDays(days[days.length - 1]!, 1)) };
}

export function browserZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
}

export function zoneNames(current: string): string[] {
  const names = new Set(Intl.supportedValuesOf('timeZone'));
  names.add('UTC');
  names.add(current);
  return [...names].sort();
}
