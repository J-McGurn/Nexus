import { useDroppable } from '@dnd-kit/core';
import type { KeyboardEvent } from 'react';
import type { CalendarItem, NexusCalendar } from '../api';
import { entryKey } from '../entryText';
import { fullDate, shortDate, weekdayName } from '../dates';
import { layoutRow, type DayCell } from '../month';
import { CalendarEntry, type EntryProps } from './CalendarEntry';
import { moveCursor, type Cursor } from './gridKeys';

/** How many lines of entries a day shows before "+ N more". */
export const monthLanes = 3;

export interface MonthViewProps {
  days: string[];
  month: string;
  today: string;
  zone: string;
  items: CalendarItem[];
  calendars: Map<string, NexusCalendar>;
  cursor: Cursor;
  /** On a narrow screen a day shows dots, and choosing it opens the day. */
  narrow: boolean;
  onCursor: (cursor: Cursor) => void;
  onCreate: (date: string) => void;
  onShowDay: (date: string) => void;
  onOpen: EntryProps['onOpen'];
  onEntryKey: EntryProps['onKey'];
}

export function MonthView(props: MonthViewProps) {
  const weeks = Array.from({ length: props.days.length / 7 }, (_, index) =>
    props.days.slice(index * 7, index * 7 + 7),
  );
  return (
    <div role="grid" aria-label="Month" className="cal-month">
      <div role="row" className="cal-month-row cal-month-head">
        {weeks[0]!.map((date) => (
          <div role="columnheader" key={date} className="cal-head-cell">
            {weekdayName(date)}
          </div>
        ))}
      </div>
      {weeks.map((week) => (
        <div role="row" key={week[0]} className="cal-month-row">
          {layoutRow(week, props.items, props.zone, monthLanes).map((cell) => (
            <Day key={cell.date} cell={cell} {...props} />
          ))}
        </div>
      ))}
    </div>
  );
}

function Day({ cell, ...props }: MonthViewProps & { cell: DayCell }) {
  const { date } = cell;
  const { setNodeRef, isOver } = useDroppable({
    id: `day:${date}`,
    data: { surface: 'day', date },
  });
  const active = props.cursor.date === date;
  const choose = () =>
    props.narrow ? props.onShowDay(date) : props.onCreate(date);

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.target !== event.currentTarget) return;
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      choose();
      return;
    }
    const next = moveCursor('month', { date, slot: props.cursor.slot }, event);
    if (next) {
      event.preventDefault();
      props.onCursor(next);
    }
  }

  const classes = [
    'cal-day',
    date.slice(0, 7) !== props.month.slice(0, 7) ? 'cal-day--outside' : null,
    date === props.today ? 'cal-day--today' : null,
    isOver ? 'cal-drop' : null,
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <div
      role="gridcell"
      ref={setNodeRef}
      className={classes}
      tabIndex={active ? 0 : -1}
      data-cell={`${date}:-1`}
      aria-current={date === props.today ? 'date' : undefined}
      onKeyDown={onKeyDown}
      onFocus={(event) => {
        if (event.target === event.currentTarget) {
          props.onCursor({ date, slot: props.cursor.slot });
        }
      }}
      onClick={(event) => {
        // Entries and the "more" button have their own actions.
        if ((event.target as HTMLElement).closest('button')) return;
        choose();
      }}
    >
      {/* The cell is named by what it holds: its date, then its entries. */}
      <span className="visually-hidden">
        {fullDate(date)},{' '}
        {cell.total === 1 ? '1 entry' : `${cell.total} entries`}
      </span>
      <span className="cal-day-number" aria-hidden="true">
        {Number(date.slice(8))}
      </span>
      {props.narrow ? (
        <span className="cal-dots" aria-hidden="true">
          {cell.lanes.map(
            (placed) =>
              placed && (
                <span
                  key={entryKey(placed.item)}
                  className={`cal-dot cal-colour-${props.calendars.get(placed.item.calendarId)?.colourKey}`}
                />
              ),
          )}
          {cell.total > 0 && <span className="cal-count">{cell.total}</span>}
        </span>
      ) : (
        <>
          {cell.lanes.map((placed, lane) =>
            placed ? (
              <CalendarEntry
                key={entryKey(placed.item)}
                item={placed.item}
                calendar={props.calendars.get(placed.item.calendarId)!}
                date={date}
                zone={props.zone}
                showTime={placed.starts}
                continuesBefore={placed.continuesBefore}
                continuesAfter={placed.continuesAfter}
                joined={!placed.starts}
                onOpen={props.onOpen}
                onKey={props.onEntryKey}
              />
            ) : (
              <span key={`gap-${lane}`} className="cal-gap" />
            ),
          )}
          {cell.hidden > 0 && (
            <button
              type="button"
              className="cal-more"
              onClick={() => props.onShowDay(date)}
            >
              + {cell.hidden} more
              <span className="visually-hidden">
                {' '}
                on {shortDate(date)}, open the day
              </span>
            </button>
          )}
        </>
      )}
    </div>
  );
}
