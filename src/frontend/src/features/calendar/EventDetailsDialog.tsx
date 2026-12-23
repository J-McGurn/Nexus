import { useState } from 'react';
import { Link } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { getProject } from '../projects/api';
import { getTask } from '../tasks/api';
import { priorityName, statusLabels } from '../tasks/taskText';
import {
  getEvent,
  type CalendarEvent,
  type CalendarItem,
  type NexusCalendar,
} from './api';
import { fullDate, shortDate } from './dates';
import { entryKey, timeRange } from './entryText';
import { describeRule } from './recurrence';
import { settleEvent } from './googleApi';
import { sendText } from './googleText';
import { spanOf } from './month';

interface DetailsProps {
  item: CalendarItem | null;
  calendar: NexusCalendar | undefined;
  zone: string;
  onClose: () => void;
  onEdit: (event: CalendarEvent) => void;
  onDelete: (event: CalendarEvent) => void;
  /** Told after a refused change was sent again or given up. */
  onSettled: (message: string) => void;
}

export function EventDetailsDialog({ item, onClose, ...props }: DetailsProps) {
  return (
    <Dialog open={item !== null} onClose={onClose} title={item?.title ?? ''}>
      {item?.kind === 'event' && (
        <EventBody key={entryKey(item)} item={item} {...props} />
      )}
      {item?.kind === 'task' && (
        <TaskBody key={entryKey(item)} item={item} {...props} />
      )}
      {item?.kind === 'project' && (
        <ProjectBody key={entryKey(item)} item={item} {...props} />
      )}
    </Dialog>
  );
}

type BodyProps = Omit<DetailsProps, 'item' | 'onClose'> & {
  item: CalendarItem;
};

function When({ item, zone }: { item: CalendarItem; zone: string }) {
  const span = spanOf(item, zone);
  return (
    <>
      <dt>When</dt>
      <dd>
        {span.first === span.last
          ? `${fullDate(span.first)}, ${timeRange(item, zone)}`
          : timeRange(item, zone)}
      </dd>
    </>
  );
}

function Calendar({ calendar }: { calendar: NexusCalendar | undefined }) {
  return (
    <>
      <dt>Calendar</dt>
      <dd>{calendar?.name}</dd>
    </>
  );
}

function EventBody({
  item,
  calendar,
  zone,
  onEdit,
  onDelete,
  onSettled,
}: BodyProps) {
  const [settling, setSettling] = useState<string | null>(null);
  const { state, reload } = useApiResource(
    `${entryKey(item)}:${item.version}`,
    (signal) => getEvent(item.id, item.occurrenceStart, signal),
  );
  if (state.kind === 'loading') return <LoadingState label="Loading event…" />;
  if (state.kind === 'error') {
    return (
      <FormAlert>
        <p>The event could not be loaded. {state.message}</p>
        <Button variant="quiet" onClick={reload}>
          Try again
        </Button>
      </FormAlert>
    );
  }
  const event = state.value;
  const fromGoogle = event.origin === 'google';

  async function settle(how: 'retry' | 'discard') {
    setSettling(how);
    try {
      await settleEvent(event.id, how);
    } catch {
      setSettling('failed');
      return;
    }
    onSettled(
      how === 'retry'
        ? `Sending ${event.title} to Google again.`
        : `Your change to ${event.title} was given up. It is read from Google again.`,
    );
  }

  return (
    <>
      <dl className="cal-details">
        <When item={item} zone={zone} />
        {event.timeZoneId && event.timeZoneId !== zone && (
          <>
            <dt>In its own time zone</dt>
            <dd>
              {event.startLocal!.replace('T', ' ')} to{' '}
              {event.endLocal!.replace('T', ' ')} ({event.timeZoneId})
            </dd>
          </>
        )}
        {!event.recurrence && event.isRecurring && fromGoogle && (
          <>
            <dt>Repeats</dt>
            <dd>
              {item.status === 'series_not_expandable'
                ? 'NEXUS cannot work out when this repeats, so only the first time is shown.'
                : 'As set in Google Calendar.'}
            </dd>
          </>
        )}
        {event.recurrence && (
          <>
            <dt>Repeats</dt>
            <dd>
              {describeRule(
                event.recurrence,
                (event.occurrenceStart ?? event.startDate!).slice(0, 10),
              )}
              {event.recurrence && item.isException
                ? '. This occurrence was changed on its own.'
                : ''}
            </dd>
          </>
        )}
        <Calendar calendar={calendar} />
        {event.guestCount > 0 && (
          <>
            <dt>Guests</dt>
            <dd>{event.guestCount}</dd>
          </>
        )}
        {event.location && (
          <>
            <dt>Location</dt>
            <dd>{event.location}</dd>
          </>
        )}
        {event.description && (
          <>
            <dt>Description</dt>
            <dd className="cal-description">{event.description}</dd>
          </>
        )}
      </dl>
      {sendText(event.sync, event.syncError) && (
        <p className="cal-send" role="status">
          {sendText(event.sync, event.syncError)}
        </p>
      )}
      {event.sync === 'failed' && (
        <>
          {settling === 'failed' && (
            <FormAlert>That could not be done. Try again.</FormAlert>
          )}
          <p className="dialog-actions">
            <Button
              variant="quiet"
              disabled={settling === 'retry' || settling === 'discard'}
              onClick={() => void settle('discard')}
            >
              Give up this change
            </Button>
            <Button
              disabled={settling === 'retry' || settling === 'discard'}
              onClick={() => void settle('retry')}
            >
              Send again
            </Button>
          </p>
        </>
      )}
      {fromGoogle && (
        <>
          <p className="muted">
            {item.editable
              ? 'From Google Calendar. Guests and reminders are managed there.'
              : 'This event is from Google Calendar. NEXUS shows it and does not change it.'}
          </p>
          {event.webLink?.startsWith('https://') && (
            <p className="dialog-actions">
              <a href={event.webLink} target="_blank" rel="noreferrer">
                Open in Google Calendar
                <span className="visually-hidden"> (opens in a new tab)</span>
              </a>
            </p>
          )}
        </>
      )}
      {item.editable && (
        <div className="dialog-actions">
          <Button
            variant="quiet"
            className="button--danger"
            onClick={() => onDelete(event)}
          >
            Delete
          </Button>
          <Button onClick={() => onEdit(event)}>Edit</Button>
        </div>
      )}
    </>
  );
}

function TaskBody({ item, calendar }: BodyProps) {
  const { state } = useApiResource(
    `task:${item.id}:${item.version}`,
    (signal) => getTask(item.id, signal),
  );
  return (
    <>
      <dl className="cal-details">
        <dt>Task</dt>
        <dd>{item.key}</dd>
        <dt>Due date</dt>
        <dd>
          {shortDate(item.startDate!)}
          {item.overdue ? ' (Overdue)' : ''}
        </dd>
        {state.kind === 'success' && (
          <>
            <dt>Status</dt>
            <dd>{statusLabels[state.value.status]}</dd>
            <dt>Priority</dt>
            <dd>{priorityName(state.value.priority)}</dd>
            {state.value.startDate && (
              <>
                <dt>Start date</dt>
                <dd>{shortDate(state.value.startDate)}</dd>
              </>
            )}
          </>
        )}
        <Calendar calendar={calendar} />
      </dl>
      {state.kind === 'error' && (
        <FormAlert>The rest of the task could not be loaded.</FormAlert>
      )}
      <p className="muted">
        Change the due date by dragging the entry, or in the task.
      </p>
      <p className="dialog-actions">
        <Link to={`/tasks/${item.id}`}>Open task</Link>
      </p>
    </>
  );
}

function ProjectBody({ item, calendar }: BodyProps) {
  const { state } = useApiResource(
    `project:${item.id}:${item.version}`,
    (signal) => getProject(item.id, signal),
  );
  return (
    <>
      <dl className="cal-details">
        <dt>Target date</dt>
        <dd>{shortDate(item.startDate!)}</dd>
        {state.kind === 'success' && (
          <>
            <dt>Status</dt>
            <dd>{state.value.status === 'archived' ? 'Archived' : 'Active'}</dd>
          </>
        )}
        <Calendar calendar={calendar} />
      </dl>
      {state.kind === 'error' && (
        <FormAlert>The rest of the project could not be loaded.</FormAlert>
      )}
      <p className="muted">
        Change the target date by dragging the entry, or in the project.
      </p>
      <p className="dialog-actions">
        <Link to={`/projects/${item.id}`}>Open project</Link>
      </p>
    </>
  );
}
