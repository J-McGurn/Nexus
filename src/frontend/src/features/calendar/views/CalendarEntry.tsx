import { useDraggable } from '@dnd-kit/core';
import type { CSSProperties, KeyboardEvent } from 'react';
import { Icon } from '../../../shared/ui/Icon';
import type { CalendarItem, NexusCalendar } from '../api';
import { entryKey, entryLabel, entryName } from '../entryText';

/** What a drag of an entry carries: which entry, from which day, and whether it moves or resizes it. */
export interface DragData {
  item: CalendarItem;
  date: string;
  mode: 'move' | 'resize';
}

export interface EntryProps {
  item: CalendarItem;
  calendar: NexusCalendar;
  /** The day this copy of the entry is drawn on. */
  date: string;
  zone: string;
  onOpen: (item: CalendarItem, date: string) => void;
  onKey: (event: KeyboardEvent, item: CalendarItem, date: string) => void;
  /** Where the entry is drawn: a time for a timed event, or a resize handle on the right or the bottom. */
  showTime?: boolean;
  resize?: 'bottom' | 'right';
  continuesBefore?: boolean;
  continuesAfter?: boolean;
  /** The entry's bar began on an earlier day of the same row, where its title is written. */
  joined?: boolean;
  style?: CSSProperties;
}

export function CalendarEntry({
  item,
  calendar,
  date,
  zone,
  onOpen,
  onKey,
  showTime = false,
  resize,
  continuesBefore = false,
  continuesAfter = false,
  joined = false,
  style,
}: EntryProps) {
  const key = entryKey(item);
  const visible = entryLabel(item, zone, showTime && !continuesBefore);
  const {
    setNodeRef: setMoveNode,
    listeners: moveListeners,
    isDragging: moving,
  } = useDraggable({
    id: `move:${key}:${date}`,
    data: { item, date, mode: 'move' } satisfies DragData,
  });
  const {
    setNodeRef: setResizeNode,
    listeners: resizeListeners,
    isDragging: resizing,
  } = useDraggable({
    id: `resize:${key}:${date}`,
    data: { item, date, mode: 'resize' } satisfies DragData,
    disabled: !resize || !item.editable,
  });
  const classes = [
    'cal-entry',
    `cal-colour-${calendar.colourKey}`,
    item.completed || item.archived ? 'cal-entry--muted' : null,
    item.overdue ? 'cal-entry--overdue' : null,
    continuesBefore ? 'cal-entry--from-before' : null,
    continuesAfter ? 'cal-entry--to-after' : null,
    joined ? 'cal-entry--joined' : null,
    moving || resizing ? 'cal-entry--dragging' : null,
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <div className="cal-entry-wrap" style={style}>
      {/* Only the pointer listeners are used: the keyboard moves entries with Alt and the arrow keys. */}
      <button
        type="button"
        ref={setMoveNode}
        {...moveListeners}
        className={classes}
        data-entry={key}
        data-entry-date={date}
        aria-label={entryName(visible, item, date, zone, calendar)}
        onClick={() => onOpen(item, date)}
        onKeyDown={(event) => onKey(event, item, date)}
      >
        {item.kind === 'task' && <Icon name="check" />}
        {item.kind === 'project' && <Icon name="flag" />}
        {item.origin === 'google' && <Icon name="google" />}
        {visible.time && (
          <span className="cal-entry-time">{visible.time}</span>
        )}{' '}
        <span className="cal-entry-title">{visible.title}</span>
        {item.isRecurring && <Icon name="repeat" />}
        {!item.editable && <Icon name="lock" />}
        {item.sync === 'pending' && <Icon name="progress" />}
        {item.sync === 'failed' && <Icon name="warning" />}
      </button>
      {resize && item.editable && !continuesAfter && (
        <span
          ref={setResizeNode}
          {...resizeListeners}
          className={`cal-resize cal-resize--${resize}`}
          data-resize={key}
          aria-hidden="true"
        />
      )}
    </div>
  );
}
