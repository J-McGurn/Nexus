import { describe, expect, it } from 'vitest';
import type { CalendarItem } from './api';
import { moveEntry, refusals, resizeEntry } from './dragModel';

const base: CalendarItem = {
  kind: 'event',
  id: 'e1',
  calendarId: 'c1',
  title: 'Entry',
  allDay: false,
  startDate: null,
  endDate: null,
  startUtc: null,
  endUtc: null,
  timeZoneId: null,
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
};

const timed: CalendarItem = {
  ...base,
  startUtc: '2027-03-27T09:00:00.000Z',
  endUtc: '2027-03-27T10:00:00.000Z',
  timeZoneId: 'Europe/London',
};
const allDay: CalendarItem = {
  ...base,
  allDay: true,
  startDate: '2026-12-23',
  endDate: '2026-12-24',
};
const task: CalendarItem = { ...allDay, kind: 'task' };
const project: CalendarItem = { ...allDay, kind: 'project' };
const london = 'Europe/London';

function schedule(outcome: ReturnType<typeof moveEntry>) {
  if (!outcome || 'refused' in outcome || outcome.change.type !== 'event') {
    throw new Error('Not a change of an event.');
  }
  return outcome.change.schedule;
}

describe('moving a timed event', () => {
  it('keeps the wall-clock time and length across a change of clocks', () => {
    const moved = moveEntry(
      timed,
      { surface: 'day', days: 1, minutes: 0 },
      london,
    );
    expect(schedule(moved)).toEqual({
      startLocal: '2027-03-28T09:00',
      endLocal: '2027-03-28T10:00',
      timeZoneId: london,
    });
  });

  it('moves by quarter hours and days in the time grid', () => {
    const moved = moveEntry(
      timed,
      { surface: 'time', days: 2, minutes: -30 },
      london,
    );
    expect(schedule(moved).startLocal).toBe('2027-03-29T08:30');
  });

  it('writes the times in the zone of the event, not the viewer', () => {
    const moved = moveEntry(
      { ...timed, timeZoneId: 'America/New_York' },
      { surface: 'time', days: 0, minutes: 60 },
      london,
    );
    expect(schedule(moved)).toEqual({
      startLocal: '2027-03-27T06:00',
      endLocal: '2027-03-27T07:00',
      timeZoneId: 'America/New_York',
    });
  });

  it('is refused on the all-day row, and does nothing where it already is', () => {
    expect(
      moveEntry(timed, { surface: 'allDay', days: 0, minutes: 0 }, london),
    ).toEqual({ refused: refusals.timedAllDay });
    expect(
      moveEntry(timed, { surface: 'time', days: 0, minutes: 0 }, london),
    ).toBeNull();
  });

  it('is resized at its end, which stays after its start', () => {
    expect(
      schedule(resizeEntry(timed, { days: 0, minutes: 45 })).endLocal,
    ).toBe('2027-03-27T10:45');
    expect(resizeEntry(timed, { days: 0, minutes: -60 })).toEqual({
      refused: refusals.end,
    });
  });
});

describe('moving an all-day event', () => {
  it('moves by days, keeping its length, and has no time', () => {
    expect(
      schedule(
        moveEntry(allDay, { surface: 'allDay', days: 9, minutes: 0 }, london),
      ),
    ).toEqual({ startDate: '2027-01-01', endDate: '2027-01-02' });
    expect(
      moveEntry(allDay, { surface: 'time', days: 0, minutes: 60 }, london),
    ).toEqual({ refused: refusals.allDayTime });
  });

  it('is resized by days, to no less than one', () => {
    expect(schedule(resizeEntry(allDay, { days: 2, minutes: 0 }))).toEqual({
      startDate: '2026-12-23',
      endDate: '2026-12-26',
    });
    expect(resizeEntry(allDay, { days: -1, minutes: 0 })).toEqual({
      refused: refusals.end,
    });
  });

  it('stays within the dates the calendar supports', () => {
    expect(
      moveEntry(
        { ...allDay, startDate: '2100-12-31', endDate: '2101-01-01' },
        { surface: 'day', days: 1, minutes: 0 },
        london,
      ),
    ).toEqual({ refused: refusals.range });
  });
});

describe('moving a task or project entry', () => {
  it.each([
    ['task', task, refusals.taskTime],
    ['project', project, refusals.projectTime],
  ])('changes the date of a %s and never gives it a time', (_, item, no) => {
    const moved = moveEntry(
      item,
      { surface: 'day', days: -3, minutes: 0 },
      london,
    );
    expect(moved).toMatchObject({
      change: { type: 'date', date: '2026-12-20' },
    });
    expect(
      moveEntry(item, { surface: 'time', days: 1, minutes: 0 }, london),
    ).toEqual({ refused: no });
    expect(resizeEntry(item, { days: 1, minutes: 0 })).toEqual({
      refused: refusals.noResize,
    });
  });
});
