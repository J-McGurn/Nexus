import { useRef, useState } from 'react';
import { ApiError } from '../../shared/api/http';
import { conflictCode } from '../../shared/api/formErrors';
import {
  listCalendars,
  rescheduleEvent,
  setProjectTargetDate,
  setTaskDueDate,
  updateCalendar,
  type CalendarItem,
  type CalendarItems,
  type NexusCalendar,
} from './api';
import type { Change } from './dragModel';
import { entryKey, recordKey } from './entryText';

interface Override {
  item: CalendarItem;
  /** Saves still on their way. */
  pending: number;
}

/** Where a saved entry is now. A change to a series can give it another record or another key. */
export interface Saved {
  id: string;
  occurrenceStart: string | null;
}

/**
 * Moves and resizes of entries. A change is shown at once, sent to the server, and undone on screen if the server
 * refuses it. Changes to one record are sent one after another, each over the version the one before returned: the
 * occurrences of a series share its version.
 */
export function useEntryChanges(
  data: CalendarItems | undefined,
  refresh: () => void,
  report: {
    moved: (item: CalendarItem, saved: Saved) => void;
    failed: (message: string) => void;
  },
) {
  const [overrides, setOverrides] = useState<ReadonlyMap<string, Override>>(
    new Map(),
  );
  const [seen, setSeen] = useState(data);
  const chains = useRef(new Map<string, Promise<void>>());
  const versions = useRef(new Map<string, string>());
  const waiting = useRef(new Map<string, number>());

  // A newer read replaces what was shown in advance of it, unless a save is still on its way.
  if (data !== seen) {
    setSeen(data);
    setOverrides(
      (current) =>
        new Map([...current].filter(([, value]) => value.pending > 0)),
    );
  }

  const items = (data?.items ?? []).map(
    (item) => overrides.get(entryKey(item))?.item ?? item,
  );

  const count = (key: string, by: number) => {
    const next = (waiting.current.get(key) ?? 0) + by;
    waiting.current.set(key, next);
    return next;
  };

  function apply(change: Change) {
    const { item } = change;
    const key = entryKey(item);
    const record = recordKey(item);
    const onEntry = count(`entry ${key}`, 1);
    count(`record ${record}`, 1);
    setOverrides((current) =>
      new Map(current).set(key, { item, pending: onEntry }),
    );

    const send = async () => {
      const version = versions.current.get(record) ?? item.version;
      let saved: string | null = null;
      try {
        let now: Saved = item;
        if (change.type === 'event') {
          const event = await rescheduleEvent(
            item.id,
            change.schedule,
            version,
            change.target,
          );
          saved = event.version;
          now = event;
        } else if (item.kind === 'task') {
          saved = await setTaskDueDate(item.id, change.date, version);
        } else {
          saved = await setProjectTargetDate(item.id, change.date, version);
        }
        versions.current.set(record, saved);
        report.moved(item, now);
      } catch (error) {
        report.failed(changeProblem(item, error));
      }

      const left = count(`entry ${key}`, -1);
      setOverrides((current) => {
        const next = new Map(current);
        const shown = next.get(key);
        if (saved === null) next.delete(key);
        else if (shown) {
          next.set(key, {
            item: { ...shown.item, version: saved },
            pending: left,
          });
        }
        return next;
      });
      if (count(`record ${record}`, -1) === 0) {
        versions.current.delete(record);
        refresh();
      }
    };
    chains.current.set(
      record,
      (chains.current.get(record) ?? Promise.resolve()).then(send),
    );
  }

  return { items, apply };
}

export function changeProblem(item: CalendarItem, error: unknown): string {
  if (error instanceof ApiError && error.code === conflictCode) {
    return `This ${item.kind} changed elsewhere, so the calendar has been reloaded.`;
  }
  if (error instanceof ApiError) {
    return Object.values(error.fieldErrors)[0]?.[0] ?? error.message;
  }
  return 'The change could not be saved.';
}

/** Visibility and colour of the calendars, saved as they are changed and put back if that fails. */
export function useCalendarDisplay(
  initial: NexusCalendar[],
  failed: (message: string) => void,
) {
  const [calendars, setCalendars] = useState(initial);
  const latest = useRef(initial);
  const chain = useRef(Promise.resolve());

  function set(next: NexusCalendar[]) {
    latest.current = next;
    setCalendars(next);
  }

  function change(
    id: string,
    patch: Partial<Pick<NexusCalendar, 'isVisible' | 'colourKey'>>,
  ) {
    set(
      latest.current.map((calendar) =>
        calendar.id === id ? { ...calendar, ...patch } : calendar,
      ),
    );
    chain.current = chain.current.then(async () => {
      try {
        const saved = await updateCalendar(
          latest.current.find((calendar) => calendar.id === id)!,
        );
        set(
          latest.current.map((calendar) =>
            calendar.id === id
              ? { ...calendar, version: saved.version }
              : calendar,
          ),
        );
      } catch {
        failed('The calendar setting could not be saved.');
        try {
          set(await listCalendars());
        } catch {
          // What could not be saved stays on screen until the next load.
        }
      }
    });
  }

  return { calendars, change };
}
