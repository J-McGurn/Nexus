import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { defaultAccount, stubApi, type FakeApi } from '../../test/fakeApi';
import { renderApp } from '../../test/renderApp';
import { ago, goToGoogle, readReturn } from './googleText';

vi.mock('./googleText', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./googleText')>();
  return { ...actual, goToGoogle: vi.fn() };
});

const owner = defaultAccount.id;
const today = '2026-12-23';

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(`${today}T10:20:00Z`));
  vi.mocked(goToGoogle).mockClear();
});
afterEach(() => vi.useRealTimers());

function setUp(): FakeApi {
  return stubApi({
    signedInAs: {
      ...defaultAccount,
      preferences: {
        theme: 'system',
        accent: 'blue',
        timeZoneId: 'Europe/London',
      },
    },
  });
}

/** A connected account with one calendar chosen and one of its events today. */
function connected(api: FakeApi) {
  const [work, holidays] = api.calendar.connectGoogle(
    owner,
    'Work',
    'Holidays',
  );
  work!.isSelected = true;
  const meeting = api.calendar.addEvent(owner, {
    title: 'Supplier call',
    calendarId: work!.id,
    startLocal: `${today}T15:00`,
    endLocal: `${today}T16:00`,
    origin: 'google',
    webLink: 'https://calendar.google.com/calendar/event?eid=abc',
  });
  return { work: work!, holidays: holidays!, meeting };
}

async function openSettings(address = '/calendar/settings') {
  const user = userEvent.setup();
  renderApp(address);
  await screen.findByRole('heading', { name: 'Google Calendar' });
  return user;
}

describe('Google in calendar settings', () => {
  it('says when this installation is not set up for Google', async () => {
    setUp();

    await openSettings();

    expect(
      await screen.findByText(/is not set up for this installation/),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Connect/ })).toBeNull();
  });

  it('explains what is read and goes to Google to connect', async () => {
    const api = setUp();
    api.calendar.google.configured = true;
    const user = await openSettings();

    await user.click(
      await screen.findByRole('button', { name: 'Connect Google Calendar' }),
    );

    expect(screen.getByText(/never sees your/)).toBeInTheDocument();
    await waitFor(() =>
      expect(goToGoogle).toHaveBeenCalledWith(
        expect.stringMatching(/^https:\/\/accounts\.google\.com\//),
      ),
    );
    await expectNoAccessibilityViolations();
    // The accessibility rules are slow over the long list of time zones.
  }, 30_000);

  it('finishes the connection with what Google sent back, and takes it out of the address', async () => {
    const api = setUp();
    api.calendar.google.configured = true;

    await openSettings(
      '/calendar/settings#google=callback&code=abc&state=fake-state',
    );

    expect(
      await screen.findByText(
        'Google is connected. Choose which calendars to show.',
      ),
    ).toBeInTheDocument();
    expect(
      await screen.findByRole('checkbox', { name: 'owner@example.test' }),
    ).not.toBeChecked();
    expect(
      api.calendar.googleRequests.filter((r) => r.includes('complete')),
    ).toEqual([
      'POST authorisations/complete {"code":"abc","state":"fake-state"}',
    ]);
    expect(screen.getByTestId('location')).not.toHaveTextContent('code=');
  });

  it.each([
    ['#google=denied', /the request was declined/],
    ['#google=failed', /could not be connected/],
    ['#google=callback&code=abc&state=other', /Start again from Calendar/],
  ])('says why a connection did not happen (%s)', async (hash, message) => {
    const api = setUp();
    api.calendar.google.configured = true;

    await openSettings(`/calendar/settings${hash}`);

    expect(await screen.findByRole('alert')).toHaveTextContent(message);
    expect(
      await screen.findByRole('button', { name: 'Connect Google Calendar' }),
    ).toBeInTheDocument();
  });

  it('chooses calendars, asks to sync and says how the last one went', async () => {
    const api = setUp();
    const { holidays } = connected(api);
    api.calendar.google.lastError = 'rate_limited';
    const user = await openSettings();

    expect(await screen.findByText('5 minutes ago')).toBeInTheDocument();
    expect(screen.getByText(/asked NEXUS to slow down/)).toBeInTheDocument();
    await user.click(await screen.findByRole('checkbox', { name: 'Holidays' }));
    expect(
      await screen.findByText(/Holidays will be shown/),
    ).toBeInTheDocument();
    expect(holidays.isSelected).toBe(true);
    await user.click(screen.getByRole('button', { name: 'Sync now' }));
    expect(
      await screen.findByText('NEXUS is reading Google Calendar now.'),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    // The accessibility rules are slow over the long list of time zones.
  }, 30_000);

  it('disconnects only after saying what will happen', async () => {
    const api = setUp();
    connected(api);
    const user = await openSettings();

    await user.click(
      await screen.findByRole('button', { name: 'Disconnect Google' }),
    );
    const dialog = screen.getByRole('dialog', { name: 'Disconnect Google?' });
    expect(dialog).toHaveTextContent(/are not changed/);
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(api.calendar.google.state).toBe('connected');

    await user.click(screen.getByRole('button', { name: 'Disconnect Google' }));
    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', {
        name: 'Disconnect',
      }),
    );

    expect(
      await screen.findByText('Google is disconnected.'),
    ).toBeInTheDocument();
    expect(api.calendar.googleRequests).toContain(
      'POST disconnect {"confirm":true}',
    );
  });

  it('offers to reconnect when Google needs it', async () => {
    const api = setUp();
    connected(api);
    api.calendar.google.state = 'needsReconnection';
    const user = await openSettings();

    await user.click(await screen.findByRole('button', { name: 'Reconnect' }));

    expect(screen.queryByRole('button', { name: 'Sync now' })).toBeNull();
    await waitFor(() => expect(goToGoogle).toHaveBeenCalled());
  });
});

describe('Google on the calendar', () => {
  async function open(path = `/calendar?view=week&date=${today}`) {
    const user = userEvent.setup();
    renderApp(path);
    await screen.findByRole('grid');
    return user;
  }
  const findEntry = () =>
    screen.findByRole('button', { name: /Supplier call,/ });

  it('lists the chosen calendars apart, with how fresh they are', async () => {
    const api = setUp();
    connected(api);

    await open();

    const sidebar = screen.getByRole('complementary', { name: 'Calendars' });
    expect(
      await within(sidebar).findByRole('heading', { name: 'Google' }),
    ).toBeInTheDocument();
    expect(
      within(sidebar).getByRole('checkbox', { name: 'Work' }),
    ).toBeChecked();
    expect(
      within(sidebar).queryByRole('checkbox', { name: 'Holidays' }),
    ).toBeNull();
    expect(sidebar).toHaveTextContent('Google synced 5 minutes ago.');
  });

  it('marks a Google event as read only and refuses to move it', async () => {
    const api = setUp();
    const { meeting } = connected(api);
    const user = await open();

    const entry = await findEntry();
    expect(entry).toHaveAccessibleName(/Google event, read only, Work$/);
    entry.focus();
    await user.keyboard('{Alt>}{ArrowDown}{/Alt}');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Google calendar “Work” is read-only in NEXUS.',
    );
    expect(api.matching('POST', /reschedule/)).toHaveLength(0);
    expect(meeting.startLocal).toBe(`${today}T15:00`);
    await expectNoAccessibilityViolations();
  });

  it('shows a Google event without edit or delete, with its page at Google', async () => {
    const api = setUp();
    connected(api);
    const user = await open();

    await user.click(await findEntry());

    const dialog = screen.getByRole('dialog', { name: 'Supplier call' });
    const link = await within(dialog).findByRole('link', {
      name: /Open in Google Calendar/,
    });
    expect(link).toHaveAttribute(
      'href',
      'https://calendar.google.com/calendar/event?eid=abc',
    );
    expect(link).toHaveAttribute('rel', 'noreferrer');
    expect(within(dialog).queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(within(dialog).queryByRole('button', { name: 'Delete' })).toBeNull();
    await expectNoAccessibilityViolations();
  });

  it('points to settings when Google needs to be connected again', async () => {
    const api = setUp();
    connected(api);
    api.calendar.google.state = 'needsReconnection';

    await open();

    expect(
      await screen.findByRole('link', {
        name: 'Google needs you to reconnect',
      }),
    ).toHaveAttribute('href', '/calendar/settings');
  });
});

describe('changing Google events', () => {
  async function open(path = `/calendar?view=week&date=${today}`) {
    const user = userEvent.setup();
    renderApp(path);
    await screen.findByRole('grid');
    return user;
  }
  const findEntry = (title: string) =>
    screen.findByRole('button', { name: new RegExp(`${title},`) });

  /** As connected, with the chosen calendar one that NEXUS may change. */
  function writable(api: FakeApi) {
    const found = connected(api);
    found.work.canModify = true;
    return found;
  }

  it('lets the user say which calendars NEXUS may change', async () => {
    const api = setUp();
    const { work } = connected(api);
    const user = await openSettings();

    await user.click(
      await screen.findByRole('checkbox', {
        name: 'Let NEXUS change events in Work',
      }),
    );

    expect(
      await screen.findByText('NEXUS can now change events in Work.'),
    ).toBeInTheDocument();
    expect(work.canModify).toBe(true);
    expect(work.isSelected).toBe(true);
  });

  it('creates an event in a changeable Google calendar, saying where it goes', async () => {
    const api = setUp();
    const { work } = writable(api);
    const user = await open();

    await user.click(screen.getByRole('button', { name: 'Create event' }));
    const dialog = await screen.findByRole('dialog', { name: 'New event' });
    const calendar = within(dialog).getByLabelText('Calendar');
    expect(
      within(calendar)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['NEXUS Personal', 'Work']);
    await user.selectOptions(calendar, work.id);

    expect(dialog).toHaveTextContent(/then sent to Google Calendar/);
    await expectNoAccessibilityViolations();
  });

  it('can edit and delete an event there, and says the deletion reaches Google', async () => {
    const api = setUp();
    const { meeting } = writable(api);
    meeting.guestCount = 3;
    const user = await open();

    await user.click(await findEntry('Supplier call'));
    const details = screen.getByRole('dialog', { name: 'Supplier call' });
    expect(await within(details).findByText('Guests')).toBeInTheDocument();
    expect(within(details).getByText('3')).toBeInTheDocument();
    expect(
      within(details).getByRole('button', { name: 'Edit' }),
    ).toBeInTheDocument();
    await user.click(within(details).getByRole('button', { name: 'Delete' }));

    expect(
      screen.getByRole('dialog', { name: 'Delete event?' }),
    ).toHaveTextContent('It will be deleted in Google Calendar too.');
  });

  it('marks what is on its way and what was refused, which can be sent again', async () => {
    const api = setUp();
    const { meeting } = writable(api);
    meeting.sync = 'failed';
    meeting.syncError = 'calendar_read_only';
    const user = await open();

    const entry = await findEntry('Supplier call');
    expect(entry).toHaveAccessibleName(/not sent to Google/);
    await user.click(entry);
    const details = screen.getByRole('dialog', { name: 'Supplier call' });
    expect(
      await within(details).findByText(
        'Not sent to Google: this calendar is read-only',
      ),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    await user.click(
      within(details).getByRole('button', { name: 'Send again' }),
    );

    expect(await findEntry('Supplier call')).toHaveAccessibleName(
      /sending to Google/,
    );
    expect(api.calendar.googleRequests).toContain('POST events/retry');
  });

  it('shows the newest notice until it is dismissed', async () => {
    const api = setUp();
    writable(api);
    api.calendar.notices = [
      {
        id: 'n1',
        kind: 'editReplacedByProvider',
        subject: 'Supplier call',
        createdUtc: `${today}T09:00:00Z`,
      },
    ];
    const user = await open();

    expect(
      await screen.findByText(
        'Your change to “Supplier call” was replaced by a later change in Google Calendar.',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Dismiss notice' }));

    await waitFor(() =>
      expect(screen.queryByText(/was replaced by a later change/)).toBeNull(),
    );
    expect(api.calendar.notices).toHaveLength(0);
  });

  it('says before disconnecting that unsent changes will be lost', async () => {
    const api = setUp();
    writable(api);
    api.calendar.google.unsentChanges = 2;
    const user = await openSettings();

    await user.click(
      await screen.findByRole('button', { name: 'Disconnect Google' }),
    );

    expect(screen.getByRole('dialog')).toHaveTextContent(
      '2 changes made here have not been sent to Google',
    );
  });
});

describe('what Google sends back and when', () => {
  it('is read only from the addresses that are its own', () => {
    expect(readReturn('')).toBeNull();
    expect(readReturn('#section')).toBeNull();
    expect(readReturn('#google=callback&code=a')).toEqual({ kind: 'failed' });
    expect(readReturn('#google=callback&code=a&state=b')).toEqual({
      kind: 'callback',
      code: 'a',
      state: 'b',
    });
  });

  it('is told in rough time', () => {
    const now = Date.parse('2026-12-23T12:00:00Z');
    expect(ago('2026-12-23T11:59:40Z', now)).toBe('just now');
    expect(ago('2026-12-23T11:59:00Z', now)).toBe('1 minute ago');
    expect(ago('2026-12-23T09:00:00Z', now)).toBe('3 hours ago');
    expect(ago('2026-12-20T12:00:00Z', now)).toBe('3 days ago');
  });

  it('never sends the browser anywhere but Google', async () => {
    const actual =
      await vi.importActual<typeof import('./googleText')>('./googleText');
    expect(() => actual.goToGoogle('https://example.test/')).toThrow();
    expect(() =>
      actual.goToGoogle('https://accounts.google.com.example.test/'),
    ).toThrow();
  });
});
