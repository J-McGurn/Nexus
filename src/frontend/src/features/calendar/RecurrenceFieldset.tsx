import { useEffect, useState } from 'react';
import { RadioGroup } from '../../shared/ui/RadioGroup';
import { SelectField } from '../../shared/ui/SelectField';
import { TextField } from '../../shared/ui/TextField';
import { frequencies, weekdays, type Frequency } from './api';
import { dateMaximum, fullDate, isDate } from './dates';
import {
  describeRule,
  monthlyChoices,
  monthlyText,
  skippedNote,
  weekdayLong,
} from './recurrence';
import {
  chooseRepeat,
  patternOf,
  preview,
  type RecurrenceValues,
} from './recurrenceValues';

const repeatNames: Record<RecurrenceValues['repeat'], string> = {
  none: 'Does not repeat',
  daily: 'Daily',
  weekly: 'Weekly',
  monthly: 'Monthly',
  yearly: 'Yearly',
  custom: 'Custom',
};

const unitNames: Record<Frequency, string> = {
  daily: 'days',
  weekly: 'weeks',
  monthly: 'months',
  yearly: 'years',
};

interface RecurrenceFieldsetProps {
  values: RecurrenceValues;
  /** The start date of the event, which some rules take their day from. */
  start: string;
  errors: Partial<Record<string, string>>;
  onChange: (values: RecurrenceValues) => void;
}

/** A text that follows another after a pause, so that a screen reader is not told of every keystroke. */
function useSettled(text: string): string {
  const [settled, setSettled] = useState('');
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(text), 800);
    return () => window.clearTimeout(timer);
  }, [text]);
  return settled;
}

export function RecurrenceFieldset({
  values,
  start,
  errors,
  onChange,
}: RecurrenceFieldsetProps) {
  const valid = values.repeat !== 'none' && isDate(start);
  const count = Number(values.count);
  const summary = valid
    ? describeRule(
        patternOf(values),
        start,
        values.ends === 'after' && Number.isInteger(count) && count >= 1
          ? Math.min(count, 999)
          : null,
      )
    : '';
  const announced = useSettled(summary);
  const next = preview(values, start);
  const note = valid ? skippedNote(patternOf(values), start) : null;

  // A change that no named choice describes is a custom rule.
  const custom = (change: Partial<RecurrenceValues>) =>
    onChange({ ...values, repeat: 'custom', ...change });

  return (
    <>
      <SelectField
        name="repeat"
        label="Repeat"
        value={values.repeat}
        onChange={(event) =>
          onChange(
            chooseRepeat(
              values,
              event.target.value as RecurrenceValues['repeat'],
              start,
            ),
          )
        }
      >
        {Object.entries(repeatNames).map(([value, name]) => (
          <option key={value} value={value}>
            {name}
          </option>
        ))}
      </SelectField>
      {values.repeat !== 'none' && (
        <fieldset className="cal-recurrence">
          <legend>Repeat rule</legend>
          <div className="cal-when">
            <TextField
              name="recurrence.interval"
              type="number"
              min={1}
              max={99}
              label="Repeats every"
              value={values.interval}
              error={errors['recurrence.interval']}
              onChange={(event) => custom({ interval: event.target.value })}
            />
            <SelectField
              name="recurrence.frequency"
              label="Unit"
              value={values.frequency}
              onChange={(event) =>
                custom({ frequency: event.target.value as Frequency })
              }
            >
              {frequencies.map((frequency) => (
                <option key={frequency} value={frequency}>
                  {unitNames[frequency]}
                </option>
              ))}
            </SelectField>
          </div>
          {values.frequency === 'weekly' && (
            <div
              role="group"
              aria-label="Repeat on"
              aria-describedby={
                errors['recurrence.weekdays'] ? 'cal-weekday-error' : undefined
              }
              className="cal-weekdays"
            >
              {weekdays.map((day) => {
                const chosen = values.weekdays.includes(day);
                return (
                  <button
                    key={day}
                    type="button"
                    name="recurrence.weekdays"
                    className={`button ${chosen ? 'button--primary' : 'button--quiet'}`}
                    aria-pressed={chosen}
                    onClick={() =>
                      custom({
                        weekdays: chosen
                          ? values.weekdays.filter((other) => other !== day)
                          : weekdays.filter(
                              (other) =>
                                other === day ||
                                values.weekdays.includes(other),
                            ),
                      })
                    }
                  >
                    {weekdayLong(day)}
                  </button>
                );
              })}
            </div>
          )}
          {values.frequency === 'weekly' && errors['recurrence.weekdays'] && (
            <p id="cal-weekday-error" className="field-error">
              {errors['recurrence.weekdays']}
            </p>
          )}
          {values.frequency === 'monthly' && isDate(start) && (
            <RadioGroup
              legend="Repeat on"
              value={values.monthlyMode}
              options={monthlyChoices(start).map((mode) => ({
                value: mode,
                label: `Each month ${monthlyText(mode, start)}`,
              }))}
              onChange={(mode) => custom({ monthlyMode: mode })}
            />
          )}
          <div className="cal-when">
            <SelectField
              name="recurrence.ends"
              label="Ends"
              value={values.ends}
              onChange={(event) =>
                onChange({
                  ...values,
                  ends: event.target.value as RecurrenceValues['ends'],
                })
              }
            >
              <option value="never">Never</option>
              <option value="onDate">On a date</option>
              <option value="after">After</option>
            </SelectField>
            {values.ends === 'onDate' && (
              <TextField
                name="recurrence.until"
                type="date"
                label="Last day"
                min={isDate(start) ? start : undefined}
                max={dateMaximum}
                value={values.until}
                error={errors['recurrence.until']}
                onChange={(event) =>
                  onChange({ ...values, until: event.target.value })
                }
              />
            )}
            {values.ends === 'after' && (
              <TextField
                name="recurrence.count"
                type="number"
                min={1}
                max={999}
                label="Times"
                value={values.count}
                error={errors['recurrence.count']}
                onChange={(event) =>
                  onChange({ ...values, count: event.target.value })
                }
              />
            )}
          </div>
          <p className="cal-summary">{summary}</p>
          <p className="visually-hidden" aria-live="polite">
            {announced}
          </p>
          {note && <p className="cal-zone">{note}</p>}
          {next.length > 0 && (
            <>
              <p className="cal-zone">The next occurrences:</p>
              <ol className="cal-next">
                {next.map((day) => (
                  <li key={day}>{fullDate(day)}</li>
                ))}
              </ol>
            </>
          )}
        </fieldset>
      )}
    </>
  );
}
