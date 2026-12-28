import {
  weekdays,
  type Frequency,
  type MonthlyMode,
  type Recurrence,
  type Weekday,
} from './api';
import { addDays, dateMaximum, fullDate, startOfWeek, weekday } from './dates';

/*
 * Repeat rules in the browser, for the editor's preview and the text that describes a rule. The server does the
 * expanding that counts. Both are tested against the same cases.
 */

/** The part of a rule that decides its days. */
export type Pattern = Pick<
  Recurrence,
  'frequency' | 'interval' | 'weekdays' | 'monthlyMode' | 'until'
>;

const pad = (value: number) => String(value).padStart(2, '0');

export const weekdayOf = (date: string): Weekday => weekdays[weekday(date)]!;

const parts = (date: string) =>
  date.split('-').map(Number) as [number, number, number];

const daysInMonth = (year: number, month: number) =>
  new Date(Date.UTC(year, month, 0)).getUTCDate();

export function isLastOfItsWeekday(date: string): boolean {
  return addDays(date, 7).slice(0, 7) !== date.slice(0, 7);
}

/** The ways a monthly series can be described for a start date. */
export function monthlyChoices(start: string): MonthlyMode[] {
  const choices: MonthlyMode[] = ['dayOfMonth'];
  if (parts(start)[2] <= 28) choices.push('nthWeekday');
  if (isLastOfItsWeekday(start)) choices.push('lastWeekday');
  return choices;
}

/** The day of a month that a monthly rule picks, or null when the month has none. */
function dayIn(
  year: number,
  month: number,
  mode: MonthlyMode,
  start: string,
): string | null {
  const [, , day] = parts(start);
  const length = daysInMonth(year, month);
  const date = (of: number) => `${year}-${pad(month)}-${pad(of)}`;
  if (mode === 'dayOfMonth') return day <= length ? date(day) : null;
  const wanted = weekday(start);
  if (mode === 'lastWeekday') {
    return date(length - ((weekday(date(length)) - wanted + 7) % 7));
  }
  const first = 1 + ((wanted - weekday(date(1)) + 7) % 7);
  return date(first + 7 * Math.floor((day - 1) / 7));
}

/** The days of a series that starts on `start`, through `last` and no later than its end, at most `limit`. */
export function occurrenceDays(
  rule: Pattern,
  start: string,
  last: string = dateMaximum,
  limit = Number.POSITIVE_INFINITY,
): string[] {
  const end = rule.until !== null && rule.until < last ? rule.until : last;
  const days: string[] = [];
  const interval = Math.max(rule.interval, 1);
  const full = () => days.length >= limit;

  if (rule.frequency === 'daily') {
    for (let day = start; day <= end && !full(); day = addDays(day, interval)) {
      days.push(day);
    }
  } else if (rule.frequency === 'weekly') {
    if (rule.weekdays.length === 0) return days;
    for (
      let week = startOfWeek(start);
      week <= end && !full();
      week = addDays(week, 7 * interval)
    ) {
      for (const [index, name] of weekdays.entries()) {
        const day = addDays(week, index);
        if (day >= start && day <= end && rule.weekdays.includes(name)) {
          if (!full()) days.push(day);
        }
      }
    }
  } else {
    const [year, month, dayNumber] = parts(start);
    const step = rule.frequency === 'monthly' ? interval : 12 * interval;
    for (let months = month - 1; !full(); months += step) {
      const inYear = year + Math.floor(months / 12);
      const inMonth = (months % 12) + 1;
      if (`${inYear}-${pad(inMonth)}-01` > end) break;
      const day =
        rule.frequency === 'monthly'
          ? dayIn(inYear, inMonth, rule.monthlyMode ?? 'dayOfMonth', start)
          : dayNumber <= daysInMonth(inYear, inMonth)
            ? `${inYear}-${pad(inMonth)}-${pad(dayNumber)}`
            : null;
      if (day !== null && day >= start && day <= end) days.push(day);
    }
  }
  return days;
}

const ordinals = ['first', 'second', 'third', 'fourth'];

const format = (options: Intl.DateTimeFormatOptions) =>
  new Intl.DateTimeFormat(undefined, { ...options, timeZone: 'UTC' });

/** The long name of a day of the week. */
export function weekdayLong(day: Weekday): string {
  // 4 January 2027 is a Monday.
  return format({ weekday: 'long' }).format(
    new Date(Date.UTC(2027, 0, 4 + weekdays.indexOf(day))),
  );
}

export function monthlyText(mode: MonthlyMode, start: string): string {
  const [, , day] = parts(start);
  if (mode === 'dayOfMonth') return `on day ${day}`;
  const name = weekdayLong(weekdayOf(start));
  return mode === 'lastWeekday'
    ? `on the last ${name}`
    : `on the ${ordinals[Math.floor((day - 1) / 7)]} ${name}`;
}

const units: Record<Frequency, string> = {
  daily: 'day',
  weekly: 'week',
  monthly: 'month',
  yearly: 'year',
};

function list(items: string[]): string {
  return items.length < 2
    ? items.join('')
    : `${items.slice(0, -1).join(', ')} and ${items[items.length - 1]}`;
}

const everyWorkingDay = ['mo', 'tu', 'we', 'th', 'fr'];

/**
 * A rule in words: "Every 2 weeks on Monday and Wednesday, until 31 March 2027". With a count, it says how many
 * occurrences there are and the date of the last.
 */
export function describeRule(
  rule: Pattern,
  start: string,
  count: number | null = null,
): string {
  const unit = units[rule.frequency];
  let text =
    rule.interval > 1 ? `Every ${rule.interval} ${unit}s` : `Every ${unit}`;
  if (rule.frequency === 'weekly') {
    const chosen = weekdays.filter((day) => rule.weekdays.includes(day));
    if (rule.interval === 1 && chosen.join() === everyWorkingDay.join()) {
      text = 'Every weekday';
    } else if (chosen.length > 0) {
      text += ` on ${list(chosen.map(weekdayLong))}`;
    }
  } else if (rule.frequency === 'monthly') {
    text += ` ${monthlyText(rule.monthlyMode ?? 'dayOfMonth', start)}`;
  } else if (rule.frequency === 'yearly') {
    text += ` on ${format({ day: 'numeric', month: 'long' }).format(new Date(`${start}T00:00:00Z`))}`;
  }
  if (count !== null) {
    const days = occurrenceDays(
      { ...rule, until: null },
      start,
      dateMaximum,
      count,
    );
    const lastDay = days[days.length - 1];
    text += `, ${count} ${count === 1 ? 'time' : 'times'}`;
    if (lastDay) text += `, until ${fullDate(lastDay)}`;
  } else if (rule.until !== null) {
    text += `, until ${fullDate(rule.until)}`;
  }
  return text;
}

/** A note where a rule passes over months or years that have no such day. */
export function skippedNote(rule: Pattern, start: string): string | null {
  const [, month, day] = parts(start);
  if (
    rule.frequency === 'monthly' &&
    (rule.monthlyMode ?? 'dayOfMonth') === 'dayOfMonth' &&
    day > 28
  ) {
    return `Months with fewer than ${day} days are skipped.`;
  }
  if (rule.frequency === 'yearly' && month === 2 && day === 29) {
    return 'Years without 29 February are skipped.';
  }
  return null;
}
