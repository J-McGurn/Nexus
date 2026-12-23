import type { KeyboardEvent } from 'react';
import { addDays, addMonths, weekday, type View } from '../dates';

/** The cell of the grid that has the tab stop. `slot` is minutes from midnight, or -1 for the all-day row. */
export interface Cursor {
  date: string;
  slot: number;
}

export const allDaySlot = -1;

/**
 * Where an arrow, Home, End or Page key takes the cursor, or null for any other key. The result may be outside the
 * period on screen, which then moves to show it.
 */
export function moveCursor(
  view: View,
  cursor: Cursor,
  event: KeyboardEvent,
): Cursor | null {
  if (event.altKey || event.ctrlKey || event.metaKey) return null;
  const { date, slot } = cursor;
  const day = (days: number) => ({ date: addDays(date, days), slot });
  const page = (direction: 1 | -1) => ({
    date:
      view === 'month'
        ? addMonths(date, direction)
        : addDays(date, direction * (view === 'week' ? 7 : 1)),
    slot,
  });
  switch (event.key) {
    case 'ArrowLeft':
      return day(-1);
    case 'ArrowRight':
      return day(1);
    case 'ArrowUp':
      if (view === 'month') return day(-7);
      return { date, slot: Math.max(slot - 15, allDaySlot) };
    case 'ArrowDown':
      if (view === 'month') return day(7);
      return {
        date,
        slot: slot === allDaySlot ? 0 : Math.min(slot + 15, 24 * 60 - 15),
      };
    case 'Home':
      return view === 'day' ? { date, slot: allDaySlot } : day(-weekday(date));
    case 'End':
      return view === 'day'
        ? { date, slot: 24 * 60 - 15 }
        : day(6 - weekday(date));
    case 'PageUp':
      return page(-1);
    case 'PageDown':
      return page(1);
    default:
      return null;
  }
}
