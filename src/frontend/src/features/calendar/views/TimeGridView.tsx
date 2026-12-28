import { useDroppable } from '@dnd-kit/core';
import {
  useEffect,
  useRef,
  type CSSProperties,
  type KeyboardEvent,
  type ReactNode,
  type Ref,
} from 'react';
import type { CalendarItem, NexusCalendar } from '../api';
import {
  fullDate,
  snapMinutes,
  timeText,
  weekdayName,
  type LocalTime,
} from '../dates';
import { entryKey } from '../entryText';
import { layoutRow } from '../month';
import {
  minimumShownMinutes,
  segmentsOn,
  sideBySide,
  type Positioned,
} from '../timeGrid';
import { CalendarEntry, type EntryProps } from './CalendarEntry';
import { allDaySlot, moveCursor, type Cursor } from './gridKeys';

/** The height of a quarter of an hour, which the drag arithmetic also uses. */
export const slotPixels = 12;

const slots = Array.from(
  { length: (24 * 60) / snapMinutes },
  (_, index) => index * snapMinutes,
);

export interface TimeGridViewProps {
  view: 'week' | 'day';
  days: string[];
  now: LocalTime;
  zone: string;
  items: CalendarItem[];
  calendars: Map<string, NexusCalendar>;
  cursor: Cursor;
  onCursor: (cursor: Cursor) => void;
  onCreate: (date: string, slot: number) => void;
  onShowDay: (date: string) => void;
  onOpen: EntryProps['onOpen'];
  onEntryKey: EntryProps['onKey'];
}

export function TimeGridView(props: TimeGridViewProps) {
  const { days, items, zone } = props;
  const scroller = useRef<HTMLDivElement>(null);

  // The working day is in view when the grid opens.
  useEffect(() => {
    if (scroller.current)
      scroller.current.scrollTop = (7 * 60 * slotPixels) / snapMinutes;
  }, [props.view]);

  const allDay = layoutRow(
    days,
    items.filter((item) => item.allDay),
    zone,
  );
  const columns = days.map((date) => sideBySide(segmentsOn(date, items, zone)));

  return (
    <div
      ref={scroller}
      className="cal-time"
      style={{ '--cal-days': days.length } as CSSProperties}
    >
      <div
        role="grid"
        aria-label={props.view === 'week' ? 'Week' : 'Day'}
        className="cal-time-grid"
      >
        <div className="cal-time-top">
          <div role="row" className="cal-time-row">
            <div role="columnheader" className="cal-time-label">
              <span className="visually-hidden">Time</span>
            </div>
            {days.map((date) => (
              <div
                role="columnheader"
                key={date}
                className={`cal-head-cell${date === props.now.date ? ' cal-head-cell--today' : ''}`}
              >
                {props.view === 'week' ? (
                  <button
                    type="button"
                    className="cal-head-day"
                    onClick={() => props.onShowDay(date)}
                  >
                    {weekdayName(date)} <strong>{Number(date.slice(8))}</strong>
                    <span className="visually-hidden">
                      , open {fullDate(date)}
                    </span>
                  </button>
                ) : (
                  <span>
                    {weekdayName(date)} <strong>{Number(date.slice(8))}</strong>
                  </span>
                )}
              </div>
            ))}
          </div>
          <div role="row" className="cal-time-row cal-allday-row">
            <div role="rowheader" className="cal-time-label">
              All day
            </div>
            {allDay.map((cell) => (
              <AllDayCell
                key={cell.date}
                date={cell.date}
                slot={allDaySlot}
                label={`${fullDate(cell.date)}, all day`}
                {...props}
              >
                {cell.lanes.map((placed, lane) =>
                  placed ? (
                    <CalendarEntry
                      key={entryKey(placed.item)}
                      item={placed.item}
                      calendar={props.calendars.get(placed.item.calendarId)!}
                      date={cell.date}
                      zone={zone}
                      resize={
                        placed.item.kind === 'event' ? 'right' : undefined
                      }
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
              </AllDayCell>
            ))}
          </div>
        </div>
        <div className="cal-time-body">
          {/* The columns that a drag of a timed event can be dropped on. */}
          <div className="cal-drop-columns" aria-hidden="true">
            <span />
            {days.map((date) => (
              <DropColumn key={date} date={date} />
            ))}
          </div>
          {slots.map((slot) => (
            <div
              role="row"
              key={slot}
              className={`cal-time-row cal-slot-row${slot % 60 === 45 ? ' cal-slot-row--hour' : ''}`}
            >
              <div role="rowheader" className="cal-time-label">
                <span
                  className={slot % 60 === 0 ? undefined : 'visually-hidden'}
                >
                  {timeText(slot)}
                </span>
              </div>
              {days.map((date, index) => (
                <Cell
                  key={date}
                  date={date}
                  slot={slot}
                  label={`${fullDate(date)}, ${timeText(slot)}`}
                  {...props}
                >
                  {date === props.now.date &&
                    props.now.minutes >= slot &&
                    props.now.minutes < slot + snapMinutes && (
                      <span
                        className="cal-now"
                        aria-hidden="true"
                        style={{
                          top:
                            ((props.now.minutes - slot) / snapMinutes) *
                            slotPixels,
                        }}
                      />
                    )}
                  {columns[index]!.filter(
                    (segment) =>
                      segment.start >= slot &&
                      segment.start < slot + snapMinutes,
                  ).map((segment) => (
                    <CalendarEntry
                      key={entryKey(segment.item)}
                      item={segment.item}
                      calendar={props.calendars.get(segment.item.calendarId)!}
                      date={date}
                      zone={zone}
                      showTime
                      resize="bottom"
                      continuesBefore={segment.continuesBefore}
                      continuesAfter={segment.continuesAfter}
                      style={placement(segment, slot)}
                      onOpen={props.onOpen}
                      onKey={props.onEntryKey}
                    />
                  ))}
                </Cell>
              ))}
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

function placement(segment: Positioned, slot: number): CSSProperties {
  const pixels = (minutes: number) => (minutes / snapMinutes) * slotPixels;
  const length = Math.max(segment.end - segment.start, minimumShownMinutes);
  return {
    position: 'absolute',
    top: pixels(segment.start - slot),
    height: pixels(length) - 1,
    left: `${(segment.column / segment.columns) * 100}%`,
    width: `${100 / segment.columns}%`,
  };
}

function DropColumn({ date }: { date: string }) {
  const { setNodeRef, isOver } = useDroppable({
    id: `time:${date}`,
    data: { surface: 'time', date },
  });
  return <span ref={setNodeRef} className={isOver ? 'cal-drop' : undefined} />;
}

type CellProps = TimeGridViewProps & {
  date: string;
  slot: number;
  label: string;
  children: ReactNode;
};

/** A cell of the all-day row, which entries can be dropped on. */
function AllDayCell(props: CellProps) {
  const { setNodeRef, isOver } = useDroppable({
    id: `allDay:${props.date}`,
    data: { surface: 'allDay', date: props.date },
  });
  return <Cell {...props} dropRef={setNodeRef} isOver={isOver} />;
}

function Cell({
  date,
  slot,
  label,
  children,
  dropRef,
  isOver = false,
  ...props
}: CellProps & { dropRef?: Ref<HTMLDivElement>; isOver?: boolean }) {
  const active = props.cursor.date === date && props.cursor.slot === slot;

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.target !== event.currentTarget) return;
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      props.onCreate(date, slot);
      return;
    }
    const next = moveCursor(props.view, { date, slot }, event);
    if (next) {
      event.preventDefault();
      props.onCursor(next);
    }
  }

  return (
    <div
      role="gridcell"
      ref={dropRef}
      className={`cal-cell${isOver ? ' cal-drop' : ''}${date === props.now.date ? ' cal-cell--today' : ''}`}
      tabIndex={active ? 0 : -1}
      data-cell={`${date}:${slot}`}
      onKeyDown={onKeyDown}
      onFocus={(event) => {
        if (event.target === event.currentTarget && !active) {
          props.onCursor({ date, slot });
        }
      }}
      onClick={(event) => {
        if ((event.target as HTMLElement).closest('button, .cal-resize'))
          return;
        props.onCreate(date, slot);
      }}
    >
      {/* The cell is named by what it holds: its date and time, then the entries that start in it. */}
      <span className="visually-hidden">{label}</span>
      {children}
    </div>
  );
}
