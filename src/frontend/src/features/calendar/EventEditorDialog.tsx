import {
  useEffect,
  useEffectEvent,
  useRef,
  useState,
  type FormEvent,
} from 'react';
import { toFormFailure, type FormFailure } from '../../shared/api/formErrors';
import { Button } from '../../shared/ui/Button';
import { Checkbox } from '../../shared/ui/Checkbox';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { SelectField } from '../../shared/ui/SelectField';
import { TextArea } from '../../shared/ui/TextArea';
import { TextField } from '../../shared/ui/TextField';
import {
  createEvent,
  getEvent,
  previewUpdate,
  updateEvent,
  type CalendarEvent,
  type EventInput,
  type NexusCalendar,
  type ResetOccurrence,
  type Scope,
} from './api';
import {
  addDays,
  dateMaximum,
  dateMinimum,
  dayMinutes,
  daysBetween,
  isDate,
  localDateTime,
  parseTime,
  timeText,
  zonedInstant,
  zoneNames,
} from './dates';
import {
  valuesOfEvent,
  type EditorTarget,
  type EventValues,
} from './editorValues';
import { RecurrenceFieldset } from './RecurrenceFieldset';
import { ResetDialog } from './ResetDialog';
import { inputOf, movedStart, recurrenceProblems } from './recurrenceValues';
import { ScopeDialog } from './ScopeDialog';

interface EditorProps {
  target: EditorTarget | null;
  calendars: NexusCalendar[];
  userZone: string;
  onClose: () => void;
  onSaved: (event: CalendarEvent, created: boolean) => void;
  /** Told when the event turns out to have changed, so that the page behind can show it as it is now. */
  onConflict: () => void;
}

export function EventEditorDialog({ target, ...props }: EditorProps) {
  return target ? <Editor target={target} {...props} /> : null;
}

const noFailure: FormFailure = { fields: {}, form: null, conflict: false };
const fieldOrder = [
  'title',
  'calendarId',
  'startDate',
  'startTime',
  'endDate',
  'endTime',
  'timeZoneId',
  'recurrence.interval',
  'recurrence.weekdays',
  'recurrence.monthlyMode',
  'recurrence.until',
  'recurrence.count',
  'location',
  'description',
] as const;

// The server names the parts of a time as one field.
const serverFields: Record<string, string> = {
  startLocal: 'startDate',
  endLocal: 'endDate',
};

function Editor({
  target,
  calendars,
  userZone,
  onClose,
  onSaved,
  onConflict,
}: EditorProps & { target: EditorTarget }) {
  const [initial, setInitial] = useState(() =>
    target.mode === 'create'
      ? target.values
      : valuesOfEvent(target.event, userZone),
  );
  const [values, setValues] = useState(initial);
  const [version, setVersion] = useState(
    target.mode === 'edit' ? target.event.version : '',
  );
  const [failure, setFailure] = useState(noFailure);
  const [pending, setPending] = useState(false);
  const [discarding, setDiscarding] = useState(false);
  // Saving a repeating event asks which occurrences, and may then ask about those changed on their own.
  const [scoping, setScoping] = useState<EventInput | null>(null);
  const [resetting, setResetting] = useState<{
    input: EventInput;
    scope: Scope;
    occurrences: ResetOccurrence[];
  } | null>(null);
  const [ruleTouched, setRuleTouched] = useState(false);
  // The occurrence being edited, which a reload of the latest version may describe anew.
  const [series, setSeries] = useState(
    target.mode === 'edit' && target.event.isRecurring ? target.event : null,
  );
  const [choosingZone, setChoosingZone] = useState(false);
  const form = useRef<HTMLFormElement>(null);
  // NEXUS calendars that hold events, and Google calendars that NEXUS may change.
  const choices = calendars.filter(
    (calendar) =>
      calendar.kind === 'personal' ||
      (calendar.kind === 'google' && calendar.isSelected && calendar.canModify),
  );
  const inGoogle = calendars.some(
    (calendar) =>
      calendar.id === values.calendarId && calendar.kind === 'google',
  );
  const guests = target.mode === 'edit' ? target.event.guestCount : 0;
  const dirty = JSON.stringify(values) !== JSON.stringify(initial);

  function requestClose() {
    if (dirty) setDiscarding(true);
    else onClose();
  }

  // The dialogs would close themselves on Escape. With unsaved changes it asks first instead, and a second Escape goes
  // back to the editor. Both are handled here: a browser may close two dialogs at one key press when the second was
  // not opened by a click.
  const onEscape = useEffectEvent((event: KeyboardEvent) => {
    if (event.key === 'Escape' && dirty && !scoping && !resetting) {
      event.preventDefault();
      setDiscarding(!discarding);
    }
  });
  useEffect(() => {
    const listener = (event: KeyboardEvent) => onEscape(event);
    window.addEventListener('keydown', listener, true);
    return () => window.removeEventListener('keydown', listener, true);
  }, []);

  // A new event starts in its title. This runs after the dialog, a child, has opened and taken the focus itself.
  useEffect(() => {
    if (target.mode === 'create') {
      form.current?.querySelector<HTMLElement>('[name="title"]')?.focus();
    }
  }, [target.mode]);

  const set = <K extends keyof EventValues>(name: K, value: EventValues[K]) =>
    setValues((previous) => ({ ...previous, [name]: value }));

  // Moving the start keeps the length of the event.
  function setStart(name: 'startDate' | 'startTime', value: string) {
    setValues((previous) => {
      const next = {
        ...previous,
        [name]: value,
        recurrence:
          name === 'startDate'
            ? movedStart(previous.recurrence, previous.startDate, value)
            : previous.recurrence,
      };
      const startTime = parseTime(previous.startTime);
      const endTime = parseTime(previous.endTime);
      const nextTime = parseTime(next.startTime);
      if (
        !isDate(previous.startDate) ||
        !isDate(previous.endDate) ||
        !isDate(next.startDate)
      ) {
        return next;
      }
      const days = daysBetween(previous.startDate, previous.endDate);
      if (previous.allDay) {
        return days < 0
          ? next
          : { ...next, endDate: addDays(next.startDate, days) };
      }
      if (startTime === null || endTime === null || nextTime === null) {
        return next;
      }
      const length = days * dayMinutes + endTime - startTime;
      if (length <= 0) return next;
      const end = nextTime + length;
      return {
        ...next,
        endDate: addDays(next.startDate, Math.floor(end / dayMinutes)),
        endTime: timeText(end % dayMinutes),
      };
    });
  }

  function fail(next: FormFailure) {
    setFailure(next);
    const first = fieldOrder.find((field) => next.fields[field]);
    if (!first) return;
    if (first === 'timeZoneId') setChoosingZone(true);
    queueMicrotask(() => {
      form.current?.querySelector<HTMLElement>(`[name="${first}"]`)?.focus();
    });
  }

  function problems(): FormFailure['fields'] {
    const fields: FormFailure['fields'] = {};
    const title = values.title.trim();
    if (title === '') fields.title = 'Enter a title.';
    else if (title.length > 200) {
      fields.title = 'The title must be at most 200 characters.';
    }
    for (const name of ['startDate', 'endDate'] as const) {
      const value = values[name];
      if (!isDate(value)) fields[name] = 'Enter a complete date.';
      else if (value < dateMinimum || value > dateMaximum) {
        fields[name] =
          `The date must be between ${dateMinimum} and ${dateMaximum}.`;
      }
    }
    if (!values.allDay) {
      for (const name of ['startTime', 'endTime'] as const) {
        if (parseTime(values[name]) === null) {
          fields[name] = 'Enter a complete time.';
        }
      }
    }
    if (Object.keys(fields).every((name) => name === 'title')) {
      const after = values.allDay
        ? values.endDate >= values.startDate
        : instantOf('end') > instantOf('start');
      if (!after) {
        fields[values.allDay ? 'endDate' : 'endTime'] =
          'The end must be after the start.';
      }
    }
    if (values.location.trim().length > 300) {
      fields.location = 'The location must be at most 300 characters.';
    }
    if (values.description.trim().length > 4000) {
      fields.description = 'The description must be at most 4000 characters.';
    }
    Object.assign(
      fields,
      recurrenceProblems(values.recurrence, values.startDate, series === null),
    );
    return fields;
  }

  function resolved(which: 'start' | 'end') {
    const date = values[`${which}Date`];
    const minutes = parseTime(values[`${which}Time`]);
    return isDate(date) && minutes !== null
      ? { minutes, ...zonedInstant(date, minutes, values.timeZoneId) }
      : null;
  }

  const instantOf = (which: 'start' | 'end') =>
    resolved(which)!.instant.getTime();

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    const fields = problems();
    if (Object.keys(fields).length > 0) {
      fail({ fields, form: null, conflict: false });
      return;
    }

    setFailure(noFailure);
    setPending(true);
    const input: EventInput = {
      title: values.title,
      location: values.location.trim() || null,
      description: values.description.trim() || null,
      allDay: values.allDay,
      ...(values.allDay
        ? {
            startDate: values.startDate,
            endDate: addDays(values.endDate, 1),
          }
        : {
            startLocal: localDateTime(
              values.startDate,
              parseTime(values.startTime)!,
            ),
            endLocal: localDateTime(values.endDate, parseTime(values.endTime)!),
            timeZoneId: values.timeZoneId,
          }),
      recurrence: inputOf(values.recurrence),
    };
    if (series) {
      setPending(false);
      setScoping(input);
      return;
    }
    await save(input);
  }

  async function chooseScope(input: EventInput, scope: Scope) {
    setScoping(null);
    if (scope === 'occurrence' || target.mode !== 'edit') {
      await save(input, scope);
      return;
    }
    // The server says what the change would reset, so that it can be said before anything is saved.
    setPending(true);
    let occurrences: ResetOccurrence[];
    try {
      occurrences = await previewUpdate(target.event.id, input, version, {
        scope,
        occurrenceStart: series!.occurrenceStart!,
      });
    } catch (error) {
      showFailure(error);
      return;
    }
    if (occurrences.length === 0) await save(input, scope);
    else {
      setPending(false);
      setResetting({ input, scope, occurrences });
    }
  }

  function showFailure(error: unknown) {
    setPending(false);
    const next = toFormFailure(error, [
      ...fieldOrder,
      ...Object.keys(serverFields),
    ]);
    next.fields = Object.fromEntries(
      Object.entries(next.fields).map(([name, message]) => [
        serverFields[name] ?? name,
        message,
      ]),
    );
    if (next.conflict) onConflict();
    fail(next);
  }

  async function save(input: EventInput, scope?: Scope) {
    setResetting(null);
    setPending(true);
    try {
      const saved =
        target.mode === 'create'
          ? await createEvent(values.calendarId, input)
          : await updateEvent(
              target.event.id,
              // One occurrence has no rule of its own.
              scope === 'occurrence'
                ? { ...input, recurrence: undefined }
                : input,
              version,
              scope && series
                ? { scope, occurrenceStart: series.occurrenceStart! }
                : undefined,
            );
      onSaved(saved, target.mode === 'create');
    } catch (error) {
      showFailure(error);
    }
  }

  async function loadLatest() {
    if (target.mode !== 'edit') return;
    setPending(true);
    try {
      const latest = await getEvent(target.event.id, series?.occurrenceStart);
      const next = valuesOfEvent(latest, values.timeZoneId);
      setInitial(next);
      setValues(next);
      setVersion(latest.version);
      setSeries(latest.isRecurring ? latest : null);
      setRuleTouched(false);
      setFailure(noFailure);
    } catch (error) {
      setFailure(toFormFailure(error, []));
    }
    setPending(false);
  }

  const notes = values.allDay
    ? []
    : (['start', 'end'] as const).flatMap((which) => {
        const found = resolved(which);
        if (!found || found.kind === 'exact') return [];
        const typed = timeText(found.minutes);
        return [
          found.kind === 'skipped'
            ? `${typed} does not exist on ${values[`${which}Date`]}, because the clocks go forward. The time is moved on by the length of the gap.`
            : `${typed} happens twice on ${values[`${which}Date`]}, because the clocks go back. The earlier one is used.`,
        ];
      });

  return (
    <>
      <Dialog
        open
        onClose={requestClose}
        title={target.mode === 'create' ? 'New event' : 'Edit event'}
      >
        <form ref={form} noValidate onSubmit={submit} aria-busy={pending}>
          {failure.conflict && (
            <FormAlert>
              <p>
                This event was changed elsewhere. Loading the latest version
                replaces what you have typed.
              </p>
              <Button variant="quiet" disabled={pending} onClick={loadLatest}>
                Load the latest version
              </Button>
            </FormAlert>
          )}
          {failure.form && <FormAlert>{failure.form}</FormAlert>}
          {inGoogle && (
            <p className="muted">
              This event is saved to NEXUS and then sent to Google Calendar.
              Google sends nobody a message about it.
              {guests > 0 &&
                ` It has ${guests === 1 ? 'one guest' : `${guests} guests`}, who stay on it.`}
            </p>
          )}
          <TextField
            name="title"
            label="Title"
            required
            value={values.title}
            error={failure.fields.title}
            onChange={(event) => set('title', event.target.value)}
          />
          <SelectField
            name="calendarId"
            label="Calendar"
            hint={
              target.mode === 'edit'
                ? 'The calendar of an event cannot be changed.'
                : undefined
            }
            disabled={target.mode === 'edit'}
            value={values.calendarId}
            error={failure.fields.calendarId}
            onChange={(event) => set('calendarId', event.target.value)}
          >
            {choices.map((calendar) => (
              <option key={calendar.id} value={calendar.id}>
                {calendar.name}
              </option>
            ))}
          </SelectField>
          <Checkbox
            name="allDay"
            label="All day"
            checked={values.allDay}
            onChange={(event) => set('allDay', event.target.checked)}
          />
          <div className="cal-when">
            <TextField
              name="startDate"
              type="date"
              label="Start date"
              min={dateMinimum}
              max={dateMaximum}
              value={values.startDate}
              error={failure.fields.startDate}
              onChange={(event) => setStart('startDate', event.target.value)}
            />
            {!values.allDay && (
              <TextField
                name="startTime"
                type="time"
                label="Start time"
                value={values.startTime}
                error={failure.fields.startTime}
                onChange={(event) => setStart('startTime', event.target.value)}
              />
            )}
          </div>
          <div className="cal-when">
            <TextField
              name="endDate"
              type="date"
              label="End date"
              min={dateMinimum}
              max={dateMaximum}
              value={values.endDate}
              error={failure.fields.endDate}
              onChange={(event) => set('endDate', event.target.value)}
            />
            {!values.allDay && (
              <TextField
                name="endTime"
                type="time"
                label="End time"
                value={values.endTime}
                error={failure.fields.endTime}
                onChange={(event) => set('endTime', event.target.value)}
              />
            )}
          </div>
          {!values.allDay &&
            (choosingZone ? (
              <SelectField
                name="timeZoneId"
                label="Time zone"
                value={values.timeZoneId}
                error={failure.fields.timeZoneId}
                onChange={(event) => set('timeZoneId', event.target.value)}
              >
                {zoneNames(values.timeZoneId).map((zone) => (
                  <option key={zone} value={zone}>
                    {zone}
                  </option>
                ))}
              </SelectField>
            ) : (
              <p className="cal-zone">
                Times are in {values.timeZoneId}.{' '}
                <Button variant="quiet" onClick={() => setChoosingZone(true)}>
                  Change time zone
                </Button>
              </p>
            ))}
          {notes.map((note) => (
            <p key={note} className="cal-zone" role="status">
              {note}
            </p>
          ))}
          <RecurrenceFieldset
            values={values.recurrence}
            start={values.startDate}
            errors={failure.fields}
            onChange={(recurrence) => {
              setRuleTouched(true);
              set('recurrence', recurrence);
            }}
          />
          <TextField
            name="location"
            label="Location"
            value={values.location}
            error={failure.fields.location}
            onChange={(event) => set('location', event.target.value)}
          />
          <TextArea
            name="description"
            label="Description"
            value={values.description}
            error={failure.fields.description}
            onChange={(event) => set('description', event.target.value)}
          />
          <div className="dialog-actions">
            <Button variant="quiet" onClick={requestClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending
                ? 'Saving…'
                : target.mode === 'create'
                  ? 'Create event'
                  : 'Save changes'}
            </Button>
          </div>
        </form>
      </Dialog>
      <ScopeDialog
        open={scoping !== null}
        action="change"
        title={initial.title}
        allowOccurrence={!ruleTouched}
        onChoose={(scope) => void chooseScope(scoping!, scope)}
        onCancel={() => setScoping(null)}
      />
      <ResetDialog
        occurrences={resetting?.occurrences ?? null}
        confirmLabel="Save and reset"
        onConfirm={() => void save(resetting!.input, resetting!.scope)}
        onCancel={() => setResetting(null)}
      />
      <ConfirmDialog
        open={discarding}
        title="Discard changes?"
        confirmLabel="Discard changes"
        pendingLabel="Discarding…"
        pending={false}
        onConfirm={onClose}
        onCancel={() => setDiscarding(false)}
      >
        <p>What you have typed has not been saved.</p>
      </ConfirmDialog>
    </>
  );
}
