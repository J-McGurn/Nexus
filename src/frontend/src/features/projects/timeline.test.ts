import { describe, expect, it } from 'vitest';
import { parseTask } from '../tasks/api';
import { timelineOf } from './timeline';

function task(values: {
  dueDate: string;
  startDate?: string;
  createdUtc?: string;
}) {
  return parseTask({
    id: values.dueDate,
    key: 'A-1',
    title: 'T',
    description: null,
    status: 'toDo',
    statusReason: null,
    priority: 3,
    startDate: values.startDate ?? null,
    dueDate: values.dueDate,
    projectId: null,
    projectName: null,
    completedUtc: null,
    createdUtc: values.createdUtc ?? '2026-12-01T12:00:00Z',
    updatedUtc: '2026-12-01T12:00:00Z',
    version: '1',
    moves: [],
  });
}

describe('the timeline layout', () => {
  it('has nothing to lay out without dated tasks', () => {
    expect(timelineOf([], '2026-12-10')).toBeNull();
  });

  it('spans from the earliest start to the latest due date, with today marked', () => {
    const chart = timelineOf(
      [task({ startDate: '2026-12-01', dueDate: '2026-12-10' })],
      '2026-12-06',
    )!;

    // Ten days: the 1st to the 10th, both included.
    expect(chart.bars[0]).toMatchObject({
      start: '2026-12-01',
      left: 0,
      width: 100,
    });
    expect(chart.todayLeft).toBe(50);
    expect(chart.ticks.map((tick) => tick.date)).toEqual([
      '2026-12-01',
      '2026-12-08',
    ]);
  });

  it('starts a bar at the day of creation without a start date, and never after its due date', () => {
    const chart = timelineOf(
      [
        task({ dueDate: '2026-12-05' }),
        // Created after it was due: a bar of one day.
        task({ dueDate: '2026-11-20' }),
      ],
      '2026-12-05',
    )!;

    expect(chart.bars.map((bar) => bar.start)).toEqual([
      '2026-12-01',
      '2026-11-20',
    ]);
    expect(chart.bars[1]!.width).toBeCloseTo(100 / 16);
  });

  it('includes today when every task is in the past, and spreads the marks over a long span', () => {
    const chart = timelineOf(
      [task({ startDate: '2025-01-01', dueDate: '2025-01-02' })],
      '2026-01-01',
    )!;

    expect(chart.todayLeft).toBeGreaterThan(99);
    expect(chart.ticks.length).toBeLessThanOrEqual(9);
  });
});
