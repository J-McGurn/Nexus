/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import {
  describeRule,
  monthlyChoices,
  occurrenceDays,
  skippedNote,
  type Pattern,
} from './recurrence';
import {
  inputOf,
  movedStart,
  noRepeat,
  recurrenceProblems,
  valuesOfRecurrence,
} from './recurrenceValues';
import { resetWarning } from './scope';

interface Case {
  name: string;
  rule: Partial<Pattern> & { frequency: Pattern['frequency'] };
  start: string;
  through: string;
  days: string[];
}

// The file the server's tests read too, relative to the frontend folder where the tests run.
const cases = JSON.parse(
  readFileSync('../../tests/fixtures/recurrence-cases.json', 'utf8'),
) as Case[];

const rule = (values: Partial<Pattern>): Pattern => ({
  frequency: 'daily',
  interval: 1,
  weekdays: [],
  monthlyMode: null,
  until: null,
  ...values,
});

describe('expanding a repeat rule', () => {
  it.each(cases)('$name', (shared) => {
    expect(
      occurrenceDays(rule(shared.rule), shared.start, shared.through),
    ).toEqual(shared.days);
  });

  it('stops after as many days as are asked for', () => {
    expect(occurrenceDays(rule({}), '2027-01-01', undefined, 2)).toEqual([
      '2027-01-01',
      '2027-01-02',
    ]);
  });
});

describe('a rule in words', () => {
  it('names the interval, the days and the end', () => {
    const text = describeRule(
      rule({
        frequency: 'weekly',
        interval: 2,
        weekdays: ['mo', 'we'],
        until: '2027-03-31',
      }),
      '2027-01-04',
    );
    expect(text).toMatch(
      /^Every 2 weeks on Monday and Wednesday, until .*31 March 2027$/,
    );
    expect(
      describeRule(
        rule({ frequency: 'weekly', weekdays: ['mo', 'tu', 'we', 'th', 'fr'] }),
        '2027-01-04',
      ),
    ).toBe('Every weekday');
    expect(
      describeRule(
        rule({ frequency: 'monthly', monthlyMode: 'nthWeekday' }),
        '2027-01-14',
      ),
    ).toBe('Every month on the second Thursday');
    expect(
      describeRule(
        rule({ frequency: 'monthly', monthlyMode: 'lastWeekday' }),
        '2027-01-29',
      ),
    ).toBe('Every month on the last Friday');
  });

  it('says how many times and when the last is', () => {
    expect(describeRule(rule({}), '2027-01-01', 3)).toMatch(
      /^Every day, 3 times, until .*3 January 2027$/,
    );
  });

  it('notes the months and years a rule passes over', () => {
    const monthly = rule({ frequency: 'monthly', monthlyMode: 'dayOfMonth' });
    expect(skippedNote(monthly, '2027-01-31')).toBe(
      'Months with fewer than 31 days are skipped.',
    );
    expect(skippedNote(monthly, '2027-01-28')).toBeNull();
    expect(skippedNote(rule({ frequency: 'yearly' }), '2028-02-29')).toBe(
      'Years without 29 February are skipped.',
    );
  });

  it('offers the monthly choices that the start date has', () => {
    expect(monthlyChoices('2027-01-14')).toEqual(['dayOfMonth', 'nthWeekday']);
    expect(monthlyChoices('2027-01-25')).toEqual([
      'dayOfMonth',
      'nthWeekday',
      'lastWeekday',
    ]);
    expect(monthlyChoices('2027-01-31')).toEqual(['dayOfMonth', 'lastWeekday']);
  });
});

describe('the repeat fields', () => {
  const start = '2027-01-04';
  const weekly = valuesOfRecurrence(
    {
      frequency: 'weekly',
      interval: 1,
      weekdays: ['mo'],
      monthlyMode: null,
      until: '2027-02-01',
    },
    start,
  );

  it('show a plain rule as its named choice, and others as custom', () => {
    expect(weekly).toMatchObject({ repeat: 'weekly', ends: 'onDate' });
    expect(
      valuesOfRecurrence(
        {
          frequency: 'daily',
          interval: 2,
          weekdays: [],
          monthlyMode: null,
          until: null,
        },
        start,
      ).repeat,
    ).toBe('custom');
    expect(inputOf(noRepeat(start))).toBeUndefined();
  });

  it('move the day of the week with the start date', () => {
    expect(movedStart(weekly, start, '2027-01-07').weekdays).toEqual(['th']);
    expect(
      movedStart(
        { ...weekly, weekdays: ['mo', 'we'] },
        '2027-01-06',
        '2027-01-07',
      ).weekdays,
    ).toEqual(['mo', 'th']);
  });

  it('report what is missing or impossible', () => {
    expect(
      recurrenceProblems(
        { ...weekly, interval: '0', weekdays: [], until: '2027-01-03' },
        start,
        true,
      ),
    ).toMatchObject({
      'recurrence.interval': expect.any(String),
      'recurrence.weekdays': 'Choose at least one day.',
      'recurrence.until': 'The repeat must not end before it starts.',
    });
    expect(
      recurrenceProblems({ ...weekly, weekdays: ['tu'] }, start, true),
    ).toHaveProperty(['recurrence.weekdays']);
    // An existing series may have been moved off its own day.
    expect(
      recurrenceProblems({ ...weekly, weekdays: ['tu'] }, start, false),
    ).toEqual({});
  });
});

describe('the warning about individually changed occurrences', () => {
  it('is given only when a change can lose them', () => {
    const time = { time: true, dates: false };
    expect(resetWarning('series', 2, time)).toBe(
      'This resets the 2 individually changed occurrences to the series.',
    );
    expect(resetWarning('following', 2, time)).toContain('from this one on');
    expect(resetWarning('series', 1, { time: false, dates: true })).toContain(
      'no longer fall on a repeat date',
    );
    expect(resetWarning('occurrence', 2, time)).toBeNull();
    expect(resetWarning('series', 0, time)).toBeNull();
    expect(resetWarning('series', 2, { time: false, dates: false })).toBeNull();
  });
});
