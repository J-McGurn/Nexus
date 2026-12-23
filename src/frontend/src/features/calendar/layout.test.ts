import { describe, expect, it } from 'vitest';
import type { CalendarItem } from './api';
import { periodDays } from './dates';
import { layoutRow } from './month';
import { segmentsOn, sideBySide } from './timeGrid';

const zone = 'Europe/London';
let next = 0;

function item(values: Partial<CalendarItem>): CalendarItem {
  next += 1;
  return {
    kind: 'event',
    id: `e${next}`,
    calendarId: 'c1',
    title: `Entry ${next}`,
    allDay: false,
    startDate: null,
    endDate: null,
    startUtc: null,
    endUtc: null,
    timeZoneId: zone,
    version: '1',
    key: null,
    status: null,
    completed: false,
    overdue: false,
    archived: false,
    isRecurring: false,
    isException: false,
    occurrenceStart: null,
    origin: 'nexus',
    editable: true,
    sync: 'sent',
    ...values,
  };
}

const days = (title: string, startDate: string, endDate: string) =>
  item({ title, allDay: true, startDate, endDate });
const hours = (title: string, start: string, end: string) =>
  item({ title, startUtc: start, endUtc: end });

describe('month layout', () => {
  const week = periodDays('week', '2026-12-23');

  it('keeps an entry over several days on one line, and counts what is hidden', () => {
    const cells = layoutRow(
      week,
      [
        hours('Later', '2026-12-23T15:00:00Z', '2026-12-23T16:00:00Z'),
        hours('Early', '2026-12-23T08:00:00Z', '2026-12-23T09:00:00Z'),
        days('Trip', '2026-12-22', '2026-12-25'),
        days('Task', '2026-12-23', '2026-12-24'),
      ],
      zone,
      3,
    );

    expect(cells[1]!.lanes[0]!.item.title).toBe('Trip');
    expect(cells[1]!.lanes[0]!.starts).toBe(true);
    expect(cells[2]!.lanes.map((placed) => placed?.item.title)).toEqual([
      'Trip',
      'Task',
      'Early',
    ]);
    expect(cells[2]!.lanes[0]!.continuesBefore).toBe(true);
    expect(cells[2]!.lanes[0]!.continuesAfter).toBe(true);
    expect(cells[2]!.hidden).toBe(1);
    expect(cells[2]!.total).toBe(4);
    expect(cells[3]!.lanes[0]!.continuesAfter).toBe(false);
    expect(cells[4]!.total).toBe(0);
  });

  it('spreads a timed event over the days it covers, but not one it ends at the start of', () => {
    const cells = layoutRow(
      week,
      [hours('Night', '2026-12-23T22:00:00Z', '2026-12-24T00:00:00Z')],
      zone,
    );
    expect(cells.map((cell) => cell.total)).toEqual([0, 0, 1, 0, 0, 0, 0]);
  });
});

describe('time grid layout', () => {
  it('cuts an event that crosses midnight into a part on each day', () => {
    const night = hours(
      'Night',
      '2026-12-23T23:00:00Z',
      '2026-12-24T01:30:00Z',
    );
    expect(segmentsOn('2026-12-23', [night], zone)).toMatchObject([
      { start: 23 * 60, end: 24 * 60, continuesAfter: true },
    ]);
    expect(segmentsOn('2026-12-24', [night], zone)).toMatchObject([
      { start: 0, end: 90, continuesBefore: true },
    ]);
    expect(segmentsOn('2026-12-25', [night], zone)).toEqual([]);
  });

  it('places overlapping events side by side and gives the others the width', () => {
    const items = [
      hours('A', '2026-12-23T09:00:00Z', '2026-12-23T11:00:00Z'),
      hours('B', '2026-12-23T09:30:00Z', '2026-12-23T10:00:00Z'),
      hours('C', '2026-12-23T09:45:00Z', '2026-12-23T10:30:00Z'),
      // Takes the column that B has left.
      hours('D', '2026-12-23T10:15:00Z', '2026-12-23T10:45:00Z'),
      hours('E', '2026-12-23T12:00:00Z', '2026-12-23T13:00:00Z'),
    ];

    const placed = sideBySide(segmentsOn('2026-12-23', items, zone));

    expect(
      placed.map((segment) => [
        segment.item.title,
        segment.column,
        segment.columns,
      ]),
    ).toEqual([
      ['A', 0, 3],
      ['B', 1, 3],
      ['C', 2, 3],
      ['D', 1, 3],
      ['E', 0, 1],
    ]);
  });
});
