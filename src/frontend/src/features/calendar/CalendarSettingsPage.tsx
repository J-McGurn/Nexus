import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { toFormFailure } from '../../shared/api/formErrors';
import { useApiResource } from '../../shared/api/useApiResource';
import { useAppearance } from '../../shared/appearance/appearanceContext';
import { Button } from '../../shared/ui/Button';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { SelectField } from '../../shared/ui/SelectField';
import { getPreferences, saveTimeZone, type CalendarPreferences } from './api';
import { browserZone, zoneNames } from './dates';
import { GoogleSettings } from './GoogleSettings';
import './Calendar.css';

export function CalendarSettingsPage() {
  const preferences = useApiResource('calendar-settings', getPreferences);
  return (
    <>
      <title>Calendar settings · NEXUS</title>
      <p>
        <Link to="/calendar">Back to calendar</Link>
      </p>
      <h1>Calendar settings</h1>
      {preferences.state.kind === 'loading' && (
        <LoadingState label="Loading settings…" />
      )}
      {preferences.state.kind === 'error' && (
        <FormAlert>
          <p>Your settings could not be loaded. {preferences.state.message}</p>
          <Button variant="quiet" onClick={preferences.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {preferences.state.kind === 'success' && (
        <TimeZoneForm saved={preferences.state.value} />
      )}
      <GoogleSettings />
    </>
  );
}

function TimeZoneForm({ saved }: { saved: CalendarPreferences }) {
  const { appearance } = useAppearance();
  const [zone, setZone] = useState(saved.timeZoneId ?? browserZone());
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState('');

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError(null);
    setDone('');
    try {
      // The appearance in use is sent with it, so that it is not changed by saving the zone.
      await saveTimeZone(appearance, zone);
      setDone(`Time zone saved: ${zone}.`);
    } catch (failure) {
      const next = toFormFailure(failure, ['timeZoneId']);
      setError(next.fields.timeZoneId ?? next.form);
    }
    setPending(false);
  }

  return (
    <form className="cal-settings" onSubmit={submit} aria-busy={pending}>
      <SelectField
        name="timeZoneId"
        label="Time zone"
        hint="Times are shown in this zone. Changing it does not move any event."
        value={zone}
        error={error ?? undefined}
        onChange={(event) => setZone(event.target.value)}
      >
        {zoneNames(zone).map((name) => (
          <option key={name} value={name}>
            {name}
          </option>
        ))}
      </SelectField>
      <Button type="submit" disabled={pending}>
        {pending ? 'Saving…' : 'Save time zone'}
      </Button>
      <p role="status">{done}</p>
    </form>
  );
}
