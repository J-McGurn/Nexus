import {
  DndContext,
  DragOverlay,
  MouseSensor,
  pointerWithin,
  TouchSensor,
  useSensor,
  useSensors,
  type DragEndEvent,
  type DragMoveEvent,
} from '@dnd-kit/core';
import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useAppearance } from '../../shared/appearance/appearanceContext';
import { useApiResource } from '../../shared/api/useApiResource';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { Icon } from '../../shared/ui/Icon';
import { LoadingState } from '../../shared/ui/LoadingState';
import { StaleNotice } from '../../shared/ui/StaleNotice';
import { useAuth } from '../auth/authContext';
import {
  deleteEvent,
  getPreferences,
  listCalendars,
  listItems,
  previewReschedule,
  saveTimeZone,
  type CalendarEvent,
  type CalendarItem,
  type NexusCalendar,
  type ResetOccurrence,
  type Scope,
} from './api';
import { CalendarSidebar } from './CalendarSidebar';
import {
  browserZone,
  daysBetween,
  fullDate,
  isDate,
  localParts,
  periodDays,
  periodHeading,
  periodRange,
  shiftPeriod,
  snapMinutes,
  timeText,
  views,
  type View,
} from './dates';
import { moveEntry, resizeEntry, type Change, type Outcome } from './dragModel';
import { entryKey, timeRange } from './entryText';
import { dismissNotice, getGoogleStatus, listNotices } from './googleApi';
import { noticeText, readOnlyText } from './googleText';
import { EventDetailsDialog } from './EventDetailsDialog';
import { newValues, type EditorTarget } from './editorValues';
import { EventEditorDialog } from './EventEditorDialog';
import { spanOf } from './month';
import { ResetDialog } from './ResetDialog';
import { scopeNames } from './scope';
import { ScopeDialog } from './ScopeDialog';
import { loadMemory, remember } from './storage';
import {
  changeProblem,
  useCalendarDisplay,
  useEntryChanges,
  type Saved,
} from './useCalendarChanges';
import { useMediaQuery } from './useMediaQuery';
import type { DragData } from './views/CalendarEntry';
import { allDaySlot, type Cursor } from './views/gridKeys';
import { MonthView } from './views/MonthView';
import { slotPixels, TimeGridView } from './views/TimeGridView';
import './Calendar.css';

const viewNames: Record<View, string> = {
  month: 'Month',
  week: 'Week',
  day: 'Day',
};

export function CalendarPage() {
  const { state } = useAuth();
  if (state.status !== 'authenticated') return null;
  return <CalendarSetup key={state.user.id} userId={state.user.id} />;
}

/** The calendar needs the user's zone and calendars before it can ask for anything else. */
function CalendarSetup({ userId }: { userId: string }) {
  const { appearance } = useAppearance();
  const setup = useApiResource('calendar-setup', async (signal) => {
    const [preferences, calendars] = await Promise.all([
      getPreferences(signal),
      listCalendars(signal),
    ]);
    if (preferences.timeZoneId) {
      return { zone: preferences.timeZoneId, calendars, unsaved: false };
    }
    // The first visit: the zone of this device becomes the user's.
    const zone = browserZone();
    try {
      await saveTimeZone(preferences.isSaved ? preferences : appearance, zone);
      return { zone, calendars, unsaved: false };
    } catch {
      return { zone, calendars, unsaved: true };
    }
  });

  return (
    <>
      <title>Calendar · NEXUS</title>
      <h1 className="visually-hidden">Calendar</h1>
      {setup.state.kind === 'loading' && (
        <LoadingState label="Loading calendar…" />
      )}
      {setup.state.kind === 'error' && (
        <FormAlert>
          <p>The calendar could not be loaded. {setup.state.message}</p>
          <Button variant="quiet" onClick={setup.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {setup.state.kind === 'success' && (
        <>
          {setup.state.value.unsaved && (
            <FormAlert>
              Your time zone could not be saved. This device’s zone is used for
              now. <Link to="/calendar/settings">Choose a time zone</Link>.
            </FormAlert>
          )}
          <Workspace
            userId={userId}
            zone={setup.state.value.zone}
            initialCalendars={setup.state.value.calendars}
          />
        </>
      )}
    </>
  );
}

/** The current moment, renewed each minute, for today and the line of the current time. */
function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 60_000);
    return () => window.clearInterval(timer);
  }, []);
  return now;
}

interface FocusRequest {
  selector: string;
  /** Wait until the items differ from these, when what is focused is about to move. */
  after?: unknown;
}

function Workspace({
  userId,
  zone,
  initialCalendars,
}: {
  userId: string;
  zone: string;
  initialCalendars: NexusCalendar[];
}) {
  const [params, setParams] = useSearchParams();
  const [memory] = useState(() => loadMemory(userId));
  const moment = useNow();
  const now = localParts(new Date(moment), zone);
  const narrow = useMediaQuery('(max-width: 47.9375rem)');

  const requestedView = params.get('view') as View;
  const requestedDate = params.get('date') ?? '';
  const view = views.includes(requestedView)
    ? requestedView
    : (memory.view ?? 'month');
  const date = isDate(requestedDate)
    ? requestedDate
    : (memory.date ?? now.date);

  // The address always says what is shown, so that reload, links and the back button work.
  useEffect(() => {
    if (requestedView !== view || requestedDate !== date) {
      setParams({ view, date }, { replace: true });
    }
    remember(userId, { view, date });
  }, [requestedView, requestedDate, view, date, userId, setParams]);

  const days = periodDays(view, date);
  const range = periodRange(view, date, zone);
  const items = useApiResource(`${range.from} ${range.to}`, (signal) =>
    listItems(range.from, range.to, signal),
  );
  // While another period loads, what was there stays on screen.
  const data =
    items.state.kind === 'success' ? items.state.value : items.lastValue;

  // Where there is no Google connection, or its state cannot be read, the calendar is as it would be without one.
  const google = useApiResource('google-status', getGoogleStatus);
  const googleStatus =
    google.state.kind === 'success' ? google.state.value : google.lastValue;
  const connected = googleStatus?.state === 'connected';
  const { refresh: refreshItems } = items;
  const { refresh: refreshGoogle } = google;

  // Events arrive from Google while the page is open: they are asked for again now and then.
  useEffect(() => {
    if (!connected) return;
    const refresh = () => {
      refreshItems();
      refreshGoogle();
    };
    const timer = window.setInterval(refresh, 120_000);
    window.addEventListener('focus', refresh);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener('focus', refresh);
    };
  }, [connected, refreshItems, refreshGoogle]);

  // While a change is on its way to Google it is looked for again shortly, which also brings its new version.
  const sending = data?.items.some((item) => item.sync === 'pending') ?? false;
  useEffect(() => {
    if (!sending) return;
    const timer = window.setInterval(refreshItems, 3000);
    return () => window.clearInterval(timer);
  }, [sending, refreshItems]);

  // The newest thing the sync did that the user has not yet dismissed. It is asked for again after each sync.
  const notices = useApiResource(
    `calendar-notices:${googleStatus?.lastSyncUtc ?? ''}:${String(sending)}`,
    listNotices,
  );
  const notice = (
    notices.state.kind === 'success' ? notices.state.value : notices.lastValue
  )?.[0];

  const [message, setMessage] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [showArchived, setShowArchived] = useState(memory.showArchived);
  const [sidebarToggled, setSidebarToggled] = useState(false);
  const [cursorState, setCursor] = useState<Cursor>({
    date,
    slot: 9 * 60,
  });
  const [details, setDetails] = useState<CalendarItem | null>(null);
  const [editor, setEditor] = useState<EditorTarget | null>(null);
  const [deleting, setDeleting] = useState<{
    event: CalendarEvent;
    scope?: Scope;
  } | null>(null);
  // A repeating event that is being deleted or moved, until it is said which occurrences.
  const [scopingDelete, setScopingDelete] = useState<CalendarEvent | null>(
    null,
  );
  const [scopingMove, setScopingMove] = useState<SeriesMove | null>(null);
  const [resettingMove, setResettingMove] = useState<{
    change: EventChange;
    original: CalendarItem;
    occurrences: ResetOccurrence[];
  } | null>(null);
  const [deletion, setDeletion] = useState({
    pending: false,
    error: null as string | null,
  });
  const [dragLabel, setDragLabel] = useState<string | null>(null);
  const focusRequest = useRef<FocusRequest | null>(null);

  function announce(text: string) {
    setProblem(null);
    setMessage(text);
  }
  function refuse(text: string) {
    setMessage('');
    setProblem(text);
  }

  const display = useCalendarDisplay(initialCalendars, refuse);
  const calendars = new Map(
    display.calendars.map((calendar) => [calendar.id, calendar]),
  );
  const changes = useEntryChanges(data, items.refresh, {
    moved: (item, saved) => {
      announce(`Moved ${item.title} to ${whenText(item, zone)}.`);
      // A move of more than one occurrence can give the entry another key. Focus goes with it.
      const before = entryKey(item);
      const after = entryKey({ kind: item.kind, ...pickPlace(saved) });
      if (
        before !== after &&
        document.activeElement?.getAttribute('data-entry') === before
      ) {
        focusRequest.current = {
          selector: `[data-entry="${after}"]`,
          after: data,
        };
      }
    },
    failed: refuse,
  });
  const shown = changes.items.filter(
    (item) =>
      calendars.get(item.calendarId)?.isVisible &&
      (showArchived || !item.archived),
  );
  const cursor = days.includes(cursorState.date)
    ? cursorState
    : {
        date: days.includes(date) ? date : days[0]!,
        slot: cursorState.slot,
      };

  useEffect(() => {
    const request = focusRequest.current;
    if (!request || (request.after !== undefined && request.after === data)) {
      return;
    }
    const element = document.querySelector<HTMLElement>(request.selector);
    if (element) {
      element.focus();
      focusRequest.current = null;
    }
  });

  function show(nextView: View, nextDate: string) {
    setProblem(null);
    setMessage('');
    setSidebarToggled(false);
    setParams({ view: nextView, date: nextDate });
  }

  function moveCursorTo(next: Cursor) {
    const slot = view === 'month' ? allDaySlot : next.slot;
    focusRequest.current = { selector: `[data-cell="${next.date}:${slot}"]` };
    setCursor(next);
    // A step past the edge of the period shows the period it leads to.
    if (!days.includes(next.date)) show(view, next.date);
  }

  const lastCalendar = () => {
    const personal = display.calendars.filter(
      (calendar) => calendar.kind === 'personal',
    );
    const remembered = loadMemory(userId).calendarId;
    return (
      personal.find((calendar) => calendar.id === remembered) ?? personal[0]!
    ).id;
  };

  // The next whole hour, or nine o'clock when it is late.
  const defaultMinutes = () => {
    const next = (Math.floor(now.minutes / 60) + 1) * 60;
    return next >= 23 * 60 ? 9 * 60 : next;
  };

  function create(on: string, slot?: number) {
    const allDay = slot === allDaySlot;
    const minutes = slot === undefined || allDay ? defaultMinutes() : slot;
    setSidebarToggled(false);
    setEditor({
      mode: 'create',
      values: newValues(lastCalendar(), zone, on, minutes, allDay),
    });
  }

  function perform(outcome: Outcome, original: CalendarItem) {
    if (!original.editable) {
      refuse(readOnlyText(calendars.get(original.calendarId)!));
      return;
    }
    if (!outcome) return;
    if ('refused' in outcome) {
      refuse(outcome.refused);
      return;
    }
    setProblem(null);
    const { change } = outcome;
    // A repeating event asks first which occurrences. Nothing moves until that is answered.
    if (change.type === 'event' && change.item.isRecurring) {
      setScopingMove({ change, original });
    } else changes.apply(change);
  }

  /** Focus goes to an entry once it is drawn, which may be in another cell than before. */
  function focusEntry(item: CalendarItem) {
    focusRequest.current = { selector: `[data-entry="${entryKey(item)}"]` };
  }

  async function moveSeries({ change, original }: SeriesMove, scope: Scope) {
    setScopingMove(null);
    const occurrenceStart = change.item.occurrenceStart!;
    const scoped: EventChange = {
      ...change,
      target: { scope, occurrenceStart },
    };
    if (scope !== 'occurrence') {
      // The server says what the move would reset, so that it can be said before anything moves.
      let occurrences: ResetOccurrence[];
      try {
        occurrences = await previewReschedule(
          change.item.id,
          change.schedule,
          original.version,
          scoped.target!,
        );
      } catch (error) {
        focusEntry(original);
        refuse(changeProblem(original, error));
        items.refresh();
        return;
      }
      if (occurrences.length > 0) {
        setResettingMove({ change: scoped, original, occurrences });
        return;
      }
    }
    focusEntry(scoped.item);
    changes.apply(scoped);
  }

  function onEntryKey(event: KeyboardEvent, item: CalendarItem) {
    if (!event.altKey || !event.key.startsWith('Arrow')) return;
    // Also stops the browser's own use of Alt with the left and right arrows while an entry has focus.
    event.preventDefault();
    event.stopPropagation();
    if (!item.editable) {
      refuse(readOnlyText(calendars.get(item.calendarId)!));
      return;
    }
    const step = event.key === 'ArrowLeft' || event.key === 'ArrowUp' ? -1 : 1;
    const vertical = event.key === 'ArrowUp' || event.key === 'ArrowDown';
    focusRequest.current = { selector: `[data-entry="${entryKey(item)}"]` };

    if (event.shiftKey) {
      if (!vertical) return;
      if (view === 'month') {
        refuse('Change the length in Week or Day view, or edit the event.');
        return;
      }
      perform(
        resizeEntry(item, {
          days: item.allDay ? step : 0,
          minutes: item.allDay ? 0 : step * snapMinutes,
        }),
        item,
      );
      return;
    }
    if (vertical && view === 'month') return;
    perform(
      moveEntry(
        item,
        vertical
          ? { surface: 'time', days: 0, minutes: step * snapMinutes }
          : {
              surface:
                view === 'month' ? 'day' : item.allDay ? 'allDay' : 'time',
              days: step,
              minutes: 0,
            },
        zone,
      ),
      item,
    );
  }

  const sensors = useSensors(
    useSensor(MouseSensor, { activationConstraint: { distance: 5 } }),
    // A hold before a touch drags, so that a swipe still scrolls.
    useSensor(TouchSensor, {
      activationConstraint: { delay: 300, tolerance: 5 },
    }),
  );

  function outcomeOfDrag(event: DragMoveEvent | DragEndEvent): Outcome {
    const source = event.active.data.current as DragData | undefined;
    const target = event.over?.data.current as
      { surface: 'day' | 'allDay' | 'time'; date: string } | undefined;
    if (!source || !target) return null;
    const minutes = Math.round(event.delta.y / slotPixels) * snapMinutes;
    if (source.mode === 'move') {
      return moveEntry(
        source.item,
        {
          surface: target.surface,
          days: daysBetween(source.date, target.date),
          minutes,
        },
        zone,
      );
    }
    return resizeEntry(source.item, {
      days: source.item.allDay
        ? daysBetween(spanOf(source.item, zone).last, target.date)
        : 0,
      minutes: source.item.allDay ? 0 : minutes,
    });
  }

  function onDragMove(event: DragMoveEvent) {
    const source = event.active.data.current as DragData | undefined;
    if (source && !source.item.editable) {
      setDragLabel(readOnlyText(calendars.get(source.item.calendarId)!));
      return;
    }
    const outcome = outcomeOfDrag(event);
    setDragLabel(
      !outcome
        ? null
        : 'refused' in outcome
          ? outcome.refused
          : whenText(outcome.change.item, zone),
    );
  }

  async function confirmDelete() {
    const { event: target, scope } = deleting!;
    setDeletion({ pending: true, error: null });
    try {
      await deleteEvent(
        target.id,
        target.version,
        scope ? { scope, occurrenceStart: target.occurrenceStart! } : undefined,
      );
    } catch (error) {
      setDeletion({
        pending: false,
        error: changeProblem({ ...details!, kind: 'event' }, error),
      });
      items.refresh();
      return;
    }
    setDeletion({ pending: false, error: null });
    setDeleting(null);
    setDetails(null);
    announce(`Deleted ${target.title}.`);
    focusRequest.current = {
      selector: `[data-cell="${cursor.date}:${view === 'month' ? allDaySlot : cursor.slot}"]`,
      after: data,
    };
    items.refresh();
  }

  function saved(event: CalendarEvent, created: boolean) {
    setEditor(null);
    remember(userId, { calendarId: event.calendarId });
    announce(
      `${created ? 'Created' : 'Saved'} ${event.title}.${
        event.warnings.includes('nonexistent_local_time')
          ? ' A time did not exist because the clocks go forward, so it was moved on.'
          : ''
      }`,
    );
    focusRequest.current = {
      selector: `[data-entry="${entryKey({ kind: 'event', ...pickPlace(event) })}"]`,
      after: data,
    };
    items.refresh();
  }

  const sidebarOpen = narrow ? sidebarToggled : !sidebarToggled;
  const viewProps = {
    days,
    zone,
    items: shown,
    calendars,
    cursor,
    onCursor: moveCursorTo,
    onShowDay: (on: string) => show('day', on),
    onOpen: (item: CalendarItem) => setDetails(item),
    onEntryKey,
  };

  return (
    <div className="cal-layout">
      <CalendarSidebar
        id="calendar-sidebar"
        open={sidebarToggled}
        calendars={display.calendars}
        google={googleStatus}
        now={moment}
        showArchived={showArchived}
        onCreate={() => create(now.date)}
        onVisible={(id, isVisible) => {
          display.change(id, { isVisible });
          announce(
            `${calendars.get(id)!.name} ${isVisible ? 'shown' : 'hidden'}.`,
          );
        }}
        onColour={(id, colourKey) => display.change(id, { colourKey })}
        onShowArchived={(value) => {
          setShowArchived(value);
          remember(userId, { showArchived: value });
          announce(`Archived projects ${value ? 'shown' : 'hidden'}.`);
        }}
      />
      <div className="cal-main">
        <div className="cal-toolbar">
          <Button
            variant="quiet"
            className="cal-sidebar-toggle"
            aria-expanded={sidebarOpen}
            aria-controls="calendar-sidebar"
            onClick={() => setSidebarToggled((value) => !value)}
          >
            <Icon name="menu" />
            Calendars
          </Button>
          <Button variant="quiet" onClick={() => show(view, now.date)}>
            Today
          </Button>
          <Button
            variant="quiet"
            aria-label={`Previous ${view}`}
            onClick={() => show(view, shiftPeriod(view, date, -1))}
          >
            <Icon name="chevronLeft" />
          </Button>
          <Button
            variant="quiet"
            aria-label={`Next ${view}`}
            onClick={() => show(view, shiftPeriod(view, date, 1))}
          >
            <Icon name="chevronRight" />
          </Button>
          <h2 className="cal-heading" aria-live="polite">
            {periodHeading(view, date)}
          </h2>
          <label className="cal-view">
            <span className="visually-hidden">View</span>
            <select
              className="control"
              value={view}
              onChange={(event) => show(event.target.value as View, date)}
            >
              {views.map((option) => (
                <option key={option} value={option}>
                  {viewNames[option]}
                </option>
              ))}
            </select>
          </label>
        </div>

        <p role="status" className="visually-hidden">
          {message}
        </p>
        {problem && (
          <FormAlert>
            <p>{problem}</p>
            <Button variant="quiet" onClick={() => setProblem(null)}>
              Dismiss
            </Button>
          </FormAlert>
        )}
        {items.state.kind === 'error' && (
          <FormAlert>
            <p>The calendar could not be loaded. {items.state.message}</p>
            <Button variant="quiet" onClick={items.reload}>
              Try again
            </Button>
          </FormAlert>
        )}
        <StaleNotice message={items.refreshError} onRetry={items.refresh} />
        {notice && (
          <FormAlert>
            <p>{noticeText(notice)}</p>
            <Button
              variant="quiet"
              onClick={() => {
                void dismissNotice(notice.id).then(
                  notices.refresh,
                  notices.refresh,
                );
              }}
            >
              Dismiss notice
            </Button>{' '}
            <Link to="/calendar/settings">All notices</Link>
          </FormAlert>
        )}
        {data?.truncated && (
          <FormAlert>
            There is more in this period than can be shown. Choose a shorter
            view to see it all.
          </FormAlert>
        )}
        {display.calendars.every((calendar) => !calendar.isVisible) && (
          <p className="cal-empty">
            No calendars are shown. Tick a calendar in the sidebar.{' '}
            <Link to="/calendar/settings">Calendar settings</Link>
          </p>
        )}

        {!data && items.state.kind === 'loading' && (
          <LoadingState label="Loading calendar…" />
        )}
        {data && (
          <DndContext
            sensors={sensors}
            collisionDetection={pointerWithin}
            onDragMove={onDragMove}
            onDragOver={onDragMove}
            onDragCancel={() => setDragLabel(null)}
            onDragEnd={(event) => {
              setDragLabel(null);
              const source = event.active.data.current as DragData;
              perform(outcomeOfDrag(event), source.item);
            }}
          >
            {view === 'month' ? (
              <MonthView
                {...viewProps}
                month={date}
                today={now.date}
                narrow={narrow}
                onCreate={(on) => create(on)}
              />
            ) : (
              <TimeGridView
                {...viewProps}
                view={view}
                now={now}
                onCreate={create}
              />
            )}
            <DragOverlay dropAnimation={null}>
              {dragLabel && <span className="cal-drag-label">{dragLabel}</span>}
            </DragOverlay>
          </DndContext>
        )}
      </div>

      <EventDetailsDialog
        item={details}
        calendar={details ? calendars.get(details.calendarId) : undefined}
        zone={zone}
        onClose={() => setDetails(null)}
        onEdit={(event) => {
          setDetails(null);
          setEditor({ mode: 'edit', event });
        }}
        onSettled={(text) => {
          setDetails(null);
          announce(text);
          items.refresh();
        }}
        onDelete={(event) => {
          setDeletion({ pending: false, error: null });
          if (event.isRecurring) setScopingDelete(event);
          else setDeleting({ event });
        }}
      />
      <EventEditorDialog
        target={editor}
        calendars={display.calendars}
        userZone={zone}
        onClose={() => setEditor(null)}
        onSaved={saved}
        onConflict={items.refresh}
      />
      <ScopeDialog
        open={scopingDelete !== null}
        action="delete"
        title={scopingDelete?.title ?? ''}
        onChoose={(scope) => {
          setDeleting({ event: scopingDelete!, scope });
          setScopingDelete(null);
        }}
        onCancel={() => setScopingDelete(null)}
      />
      <ScopeDialog
        open={scopingMove !== null}
        action="move"
        title={scopingMove?.change.item.title ?? ''}
        onChoose={(scope) => void moveSeries(scopingMove!, scope)}
        onCancel={() => {
          focusEntry(scopingMove!.original);
          setScopingMove(null);
        }}
      />
      <ResetDialog
        occurrences={resettingMove?.occurrences ?? null}
        confirmLabel="Move and reset"
        onConfirm={() => {
          focusEntry(resettingMove!.change.item);
          changes.apply(resettingMove!.change);
          setResettingMove(null);
        }}
        onCancel={() => {
          focusEntry(resettingMove!.original);
          setResettingMove(null);
        }}
      />
      <ConfirmDialog
        open={deleting !== null}
        title="Delete event?"
        confirmLabel="Delete event"
        pendingLabel="Deleting…"
        pending={deletion.pending}
        error={deletion.error}
        onConfirm={confirmDelete}
        onCancel={() => setDeleting(null)}
      >
        <p>
          {deleting?.scope
            ? `${scopeNames[deleting.scope]} of “${deleting.event.title}” will be deleted.`
            : `“${deleting?.event.title}” will be deleted.`}{' '}
          {deleting?.event.origin === 'google' &&
            'It will be deleted in Google Calendar too. '}
          This cannot be undone.
        </p>
      </ConfirmDialog>
    </div>
  );
}

type EventChange = Extract<Change, { type: 'event' }>;

interface SeriesMove {
  change: EventChange;
  /** The entry as it was before the move. */
  original: CalendarItem;
}

const pickPlace = ({ id, occurrenceStart }: Saved) => ({ id, occurrenceStart });

/** Where an entry now is, for announcements: "Tuesday 29 December 2026, 11:00". */
function whenText(item: CalendarItem, zone: string): string {
  if (item.allDay) {
    const span = spanOf(item, zone);
    return span.first === span.last
      ? fullDate(span.first)
      : `${fullDate(span.first)}, ${timeRange(item, zone)}`;
  }
  const start = localParts(item.startUtc!, zone);
  return `${fullDate(start.date)}, ${timeText(start.minutes)}`;
}
