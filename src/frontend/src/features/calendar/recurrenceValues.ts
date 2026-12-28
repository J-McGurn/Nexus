import type { Recurrence, RecurrenceInput, Weekday } from './api';
import { isDate } from './dates';
import {
  monthlyChoices,
  occurrenceDays,
  weekdayOf,
  type Pattern,
} from './recurrence';

/** What the editor's repeat fields hold. */
export interface RecurrenceValues {
  repeat: 'none' | 'daily' | 'weekly' | 'monthly' | 'yearly' | 'custom';
  frequency: Recurrence['frequency'];
  interval: string;
  weekdays: Weekday[];
  monthlyMode: NonNullable<Recurrence['monthlyMode']>;
  ends: RecurrenceInput['ends'];
  until: string;
  count: string;
}

export function noRepeat(start: string): RecurrenceValues {
  return {
    repeat: 'none',
    frequency: 'weekly',
    interval: '1',
    weekdays: [weekdayOf(start)],
    monthlyMode: 'dayOfMonth',
    ends: 'never',
    until: '',
    count: '10',
  };
}

export function valuesOfRecurrence(
  rule: Recurrence | null,
  start: string,
): RecurrenceValues {
  const blank = noRepeat(start);
  if (!rule) return blank;
  // A rule that one of the named choices would make is shown as that choice.
  const simple =
    rule.interval === 1 &&
    (rule.frequency !== 'weekly' ||
      rule.weekdays.join() === weekdayOf(start)) &&
    (rule.frequency !== 'monthly' || rule.monthlyMode === 'dayOfMonth');
  return {
    ...blank,
    repeat: simple ? rule.frequency : 'custom',
    frequency: rule.frequency,
    interval: String(rule.interval),
    weekdays: rule.frequency === 'weekly' ? [...rule.weekdays] : blank.weekdays,
    monthlyMode: rule.monthlyMode ?? 'dayOfMonth',
    ends: rule.until === null ? 'never' : 'onDate',
    until: rule.until ?? '',
  };
}

/** A choice from the Repeat list. A named one sets a plain rule of that kind, and keeps how it ends. */
export function chooseRepeat(
  values: RecurrenceValues,
  repeat: RecurrenceValues['repeat'],
  start: string,
): RecurrenceValues {
  if (repeat === 'none' || repeat === 'custom') return { ...values, repeat };
  return {
    ...values,
    repeat,
    frequency: repeat,
    interval: '1',
    weekdays: [weekdayOf(start)],
    monthlyMode: 'dayOfMonth',
  };
}

/** When the start date changes, the day of a rule that came from the old date comes from the new one. */
export function movedStart(
  values: RecurrenceValues,
  from: string,
  to: string,
): RecurrenceValues {
  if (!isDate(from) || !isDate(to)) return values;
  const old = weekdayOf(from);
  const next = weekdayOf(to);
  return {
    ...values,
    weekdays: values.weekdays.includes(old)
      ? [...new Set(values.weekdays.map((day) => (day === old ? next : day)))]
      : values.weekdays,
    monthlyMode: monthlyChoices(to).includes(values.monthlyMode)
      ? values.monthlyMode
      : 'dayOfMonth',
  };
}

export function patternOf(values: RecurrenceValues): Pattern {
  return {
    frequency: values.frequency,
    interval: Number(values.interval) || 1,
    weekdays: values.frequency === 'weekly' ? values.weekdays : [],
    monthlyMode: values.frequency === 'monthly' ? values.monthlyMode : null,
    until:
      values.ends === 'onDate' && isDate(values.until) ? values.until : null,
  };
}

/** The next days the rule being edited would give, from the start date. */
export function preview(
  values: RecurrenceValues,
  start: string,
  limit = 3,
): string[] {
  if (values.repeat === 'none' || !isDate(start)) return [];
  const count = Number(values.count);
  return occurrenceDays(
    patternOf(values),
    start,
    undefined,
    values.ends === 'after' && count >= 1 ? Math.min(limit, count) : limit,
  );
}

export function inputOf(values: RecurrenceValues): RecurrenceInput | undefined {
  if (values.repeat === 'none') return undefined;
  const pattern = patternOf(values);
  return {
    ...pattern,
    ends: values.ends,
    count: values.ends === 'after' ? Number(values.count) : null,
  };
}

/** Field problems, keyed by the field's name in the form. */
export function recurrenceProblems(
  values: RecurrenceValues,
  start: string,
  isNew: boolean,
): Record<string, string> {
  const problems: Record<string, string> = {};
  if (values.repeat === 'none') return problems;
  const interval = Number(values.interval);
  if (!Number.isInteger(interval) || interval < 1 || interval > 99) {
    problems['recurrence.interval'] = 'Enter a number from 1 to 99.';
  }
  if (values.frequency === 'weekly') {
    if (values.weekdays.length === 0) {
      problems['recurrence.weekdays'] = 'Choose at least one day.';
    } else if (
      isNew &&
      isDate(start) &&
      !values.weekdays.includes(weekdayOf(start))
    ) {
      problems['recurrence.weekdays'] =
        'Include the day of the week of the start date, or change the start date.';
    }
  }
  if (values.ends === 'onDate') {
    if (!isDate(values.until)) {
      problems['recurrence.until'] = 'Enter a complete date.';
    } else if (isDate(start) && values.until < start) {
      problems['recurrence.until'] =
        'The repeat must not end before it starts.';
    }
  }
  const count = Number(values.count);
  if (
    values.ends === 'after' &&
    (!Number.isInteger(count) || count < 1 || count > 999)
  ) {
    problems['recurrence.count'] = 'Enter a number from 1 to 999.';
  }
  return problems;
}
