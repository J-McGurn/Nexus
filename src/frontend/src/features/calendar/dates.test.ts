import { describe, expect, it } from 'vitest';
import {
  addMonths,
  localParts,
  periodDays,
  periodRange,
  shiftPeriod,
  startOfWeek,
  zonedInstant,
} from './dates';

const at = (date: string, time: string, zone: string) => {
  const [hours, minutes] = time.split(':').map(Number) as [number, number];
  const result = zonedInstant(date, hours * 60 + minutes, zone);
  return [result.instant.toISOString(), result.kind];
};

describe('calendar dates', () => {
  it('shows six weeks from a Monday for a month', () => {
    const days = periodDays('month', '2026-12-23');
    expect(days).toHaveLength(42);
    expect(days[0]).toBe('2026-11-30');
    expect(days[41]).toBe('2027-01-10');
    expect(periodDays('week', '2026-12-23')[0]).toBe('2026-12-21');
    expect(startOfWeek('2026-12-27')).toBe('2026-12-21');
    expect(periodDays('day', '2026-12-23')).toEqual(['2026-12-23']);
  });

  it('moves a period on, keeping the day where the month has one', () => {
    expect(shiftPeriod('month', '2027-01-31', 1)).toBe('2027-02-28');
    expect(addMonths('2027-12-31', 2)).toBe('2028-02-29');
    expect(shiftPeriod('week', '2026-12-30', 1)).toBe('2027-01-06');
    expect(shiftPeriod('day', '2026-12-31', 1)).toBe('2027-01-01');
  });

  // The same cases as the server's, so that the two agree.
  it.each([
    ['Europe/London', '2026-12-23', '10:00', '2026-12-23T10:00:00.000Z'],
    ['Europe/London', '2027-06-23', '10:00', '2027-06-23T09:00:00.000Z'],
    ['America/New_York', '2027-07-15', '09:00', '2027-07-15T13:00:00.000Z'],
    ['Australia/Sydney', '2027-01-15', '09:00', '2027-01-14T22:00:00.000Z'],
    ['Pacific/Auckland', '2027-07-15', '09:00', '2027-07-14T21:00:00.000Z'],
    ['Asia/Kolkata', '2026-12-23', '10:00', '2026-12-23T04:30:00.000Z'],
  ])('reads a time in %s', (zone, date, time, instant) => {
    expect(at(date, time, zone)).toEqual([instant, 'exact']);
    expect(localParts(instant, zone)).toEqual({
      date,
      minutes: Number(time.slice(0, 2)) * 60 + Number(time.slice(3)),
    });
  });

  it.each([
    ['Europe/London', '2027-03-28', '01:30', '2027-03-28T01:30:00.000Z'],
    ['America/New_York', '2027-03-14', '02:30', '2027-03-14T07:30:00.000Z'],
    ['Australia/Sydney', '2027-10-03', '02:30', '2027-10-02T16:30:00.000Z'],
    ['Pacific/Auckland', '2027-09-26', '02:30', '2027-09-25T14:30:00.000Z'],
  ])('moves on a time the clocks skip in %s', (zone, date, time, instant) => {
    expect(at(date, time, zone)).toEqual([instant, 'skipped']);
  });

  it.each([
    ['Europe/London', '2027-10-31', '01:30', '2027-10-31T00:30:00.000Z'],
    ['America/New_York', '2027-11-07', '01:30', '2027-11-07T05:30:00.000Z'],
    ['Australia/Sydney', '2027-04-04', '02:30', '2027-04-03T15:30:00.000Z'],
  ])(
    'takes the earlier of a time that happens twice in %s',
    (zone, date, time, instant) => {
      expect(at(date, time, zone)).toEqual([instant, 'repeated']);
    },
  );

  it('gives the range of a period as instants in the zone', () => {
    expect(periodRange('day', '2027-06-23', 'Europe/London')).toEqual({
      from: '2027-06-22T23:00:00Z',
      to: '2027-06-23T23:00:00Z',
    });
    // A week that loses an hour.
    expect(periodRange('week', '2027-03-24', 'Europe/London')).toEqual({
      from: '2027-03-22T00:00:00Z',
      to: '2027-03-28T23:00:00Z',
    });
  });
});
