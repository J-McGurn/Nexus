import { Link } from 'react-router';
import { Button } from '../../shared/ui/Button';
import { Checkbox } from '../../shared/ui/Checkbox';
import { Icon } from '../../shared/ui/Icon';
import { colourKeys, type ColourKey, type NexusCalendar } from './api';
import type { GoogleStatus } from './googleApi';
import { ago } from './googleText';

const colourNames: Record<ColourKey, string> = {
  blue: 'Blue',
  teal: 'Teal',
  violet: 'Violet',
  rose: 'Rose',
  amber: 'Amber',
  green: 'Green',
  slate: 'Slate',
  orange: 'Orange',
};

interface SidebarProps {
  id: string;
  /**
   * Whether the button that shows or hides the sidebar has been used. On a phone that opens it as a drawer, and on a
   * screen between a phone and a wide one it closes it.
   */
  open: boolean;
  calendars: NexusCalendar[];
  /** The connection to Google, once known. */
  google: GoogleStatus | undefined;
  now: number;
  showArchived: boolean;
  onCreate: () => void;
  onVisible: (id: string, visible: boolean) => void;
  onColour: (id: string, colour: ColourKey) => void;
  onShowArchived: (show: boolean) => void;
}

export function CalendarSidebar({
  id,
  open,
  calendars,
  google,
  now,
  showArchived,
  onCreate,
  onVisible,
  onColour,
  onShowArchived,
}: SidebarProps) {
  return (
    <aside
      id={id}
      className={`cal-sidebar${open ? ' cal-sidebar--open' : ''}`}
      aria-label="Calendars"
    >
      <Button onClick={onCreate}>
        <Icon name="plus" />
        Create event
      </Button>
      <h2 className="cal-sidebar-heading">NEXUS</h2>
      <CalendarList
        calendars={calendars.filter((calendar) => calendar.kind !== 'google')}
        onVisible={onVisible}
        onColour={onColour}
      />
      {google && google.state !== 'none' && (
        <>
          <h2 className="cal-sidebar-heading">Google</h2>
          <CalendarList
            calendars={calendars.filter(
              (calendar) => calendar.kind === 'google' && calendar.isSelected,
            )}
            onVisible={onVisible}
            onColour={onColour}
          />
          <p className="cal-sync-line">
            {google.state === 'needsReconnection' ? (
              <Link to="/calendar/settings">Google needs you to reconnect</Link>
            ) : (
              <>
                {google.lastSyncUtc
                  ? `Google synced ${ago(google.lastSyncUtc, now)}.`
                  : 'Google has not been read yet.'}
                {google.lastError && (
                  <>
                    {' '}
                    <Link to="/calendar/settings">The last sync failed</Link>.
                  </>
                )}
              </>
            )}
          </p>
        </>
      )}
      <Checkbox
        label="Show archived projects"
        checked={showArchived}
        onChange={(event) => onShowArchived(event.target.checked)}
      />
      <p className="cal-sidebar-footer">
        <Link to="/calendar/settings">Calendar settings</Link>
      </p>
    </aside>
  );
}

function CalendarList({
  calendars,
  onVisible,
  onColour,
}: Pick<SidebarProps, 'calendars' | 'onVisible' | 'onColour'>) {
  return (
    <ul className="cal-list">
      {calendars.map((calendar) => (
        <li key={calendar.id} className={`cal-colour-${calendar.colourKey}`}>
          <Checkbox
            label={calendar.name}
            hint={
              calendar.kind === 'google' && !calendar.canModify
                ? 'Read only'
                : undefined
            }
            checked={calendar.isVisible}
            onChange={(event) => onVisible(calendar.id, event.target.checked)}
          />
          <details className="cal-colour-picker">
            <summary>
              Colour
              <span className="visually-hidden"> of {calendar.name}</span>
            </summary>
            <fieldset>
              <legend className="visually-hidden">
                Colour of {calendar.name}
              </legend>
              {colourKeys.map((colour) => (
                <label key={colour} className={`cal-colour-${colour}`}>
                  <input
                    type="radio"
                    name={`colour-${calendar.id}`}
                    checked={calendar.colourKey === colour}
                    onChange={() => onColour(calendar.id, colour)}
                  />
                  <span className="cal-swatch" aria-hidden="true" />
                  {colourNames[colour]}
                </label>
              ))}
            </fieldset>
          </details>
        </li>
      ))}
    </ul>
  );
}
