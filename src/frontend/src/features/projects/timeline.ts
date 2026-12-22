import { localToday } from '../../shared/dates';
import type { Task } from '../tasks/api';

const dayLength = 86_400_000;

// Date-only values are counted in UTC, so that no time zone or daylight saving moves them.
const dayNumber = (date: string) =>
  Math.round(Date.parse(`${date}T00:00:00Z`) / dayLength);
const dateOf = (day: number) =>
  new Date(day * dayLength).toISOString().slice(0, 10);

export interface TimelineBar {
  task: Task;
  /** The date the bar begins: the start date, or the day the task was created. */
  start: string;
  /** Percentages of the chart's width. */
  left: number;
  width: number;
}

export interface Timeline {
  bars: TimelineBar[];
  ticks: { date: string; left: number }[];
  todayLeft: number;
}

/** Lays out dated tasks on a span that holds all of them and today. Null when there is nothing to lay out. */
export function timelineOf(tasks: Task[], today: string): Timeline | null {
  if (tasks.length === 0) return null;

  const spans = tasks.map((task) => {
    const end = dayNumber(task.dueDate!);
    const wanted = task.startDate ?? localToday(new Date(task.createdUtc));
    // A task created after it was due still has a bar of one day.
    return { task, start: Math.min(dayNumber(wanted), end), end };
  });
  const now = dayNumber(today);
  const first = Math.min(now, ...spans.map((span) => span.start));
  const last = Math.max(now, ...spans.map((span) => span.end)) + 1;
  const length = last - first;
  const at = (day: number) => ((day - first) / length) * 100;

  // Weekly marks, spread out when the span is long so that they do not run into each other.
  const step = 7 * Math.max(1, Math.ceil(length / 56));
  const ticks = [];
  for (let day = first; day < last; day += step) {
    ticks.push({ date: dateOf(day), left: at(day) });
  }

  return {
    bars: spans.map(({ task, start, end }) => ({
      task,
      start: dateOf(start),
      left: at(start),
      width: at(end + 1) - at(start),
    })),
    ticks,
    todayLeft: at(now),
  };
}
