import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { renderApp } from '../../test/renderApp';
import { defaultAccount, stubApi, type FakeApi } from '../../test/fakeApi';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { fullDate } from './dates';

const owner = defaultAccount.id;
const today = '2026-12-23';

beforeEach(() => {
  // Only the date is faked, so that waiting works as usual.
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(`${today}T10:20:00Z`));
});
afterEach(() => vi.useRealTimers());

function setUp(timeZoneId: string | null = 'Europe/London'): FakeApi {
  return stubApi({
    signedInAs: {
      ...defaultAccount,
      preferences: {
        theme: 'system',
        accent: 'blue',
        ...(timeZoneId ? { timeZoneId } : {}),
      },
    },
  });
}

function seed(api: FakeApi) {
  const review = api.calendar.addEvent(owner, {
    title: 'Design review',
    startLocal: `${today}T14:00`,
    endLocal: `${today}T14:30`,
  });
  const task = api.modules.addTask(owner, {
    title: 'Send invoice',
    dueDate: today,
  });
  const project = api.modules.addProject(owner, {
    name: 'Website',
    targetDate: '2026-12-29',
  });
  return { review, task, project };
}

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const day = (date: string) =>
  screen.getByRole('gridcell', {
    name: new RegExp(`^${escape(fullDate(date))},`),
  });
const slot = (date: string, time: string) =>
  screen.getByRole('gridcell', { name: `${fullDate(date)}, ${time}` });
// An entry's name begins with what it shows: its time or key, then its title.
const entry = (title: string) =>
  screen.getByRole('button', { name: new RegExp(`${title},`) });
const findEntry = (title: string) =>
  screen.findByRole('button', { name: new RegExp(`${title},`) });
const itemReads = (api: FakeApi) =>
  api.matching('GET', /^\/api\/v1\/calendar\/items/).length;

async function open(path = '/calendar') {
  const user = userEvent.setup();
  renderApp(path);
  await screen.findByRole('grid');
  return user;
}

describe('the calendar page', () => {
  it('opens on the month, with events, task due dates and project deadlines on their days', async () => {
    const api = setUp();
    seed(api);

    await open();

    expect(await findEntry('Design review')).toBeInTheDocument();
    expect(document.title).toBe('Calendar · NEXUS');
    expect(screen.getByRole('grid', { name: 'Month' })).toBeInTheDocument();
    expect(within(day(today)).getByText('Design review')).toBeInTheDocument();
    expect(entry('Send invoice')).toHaveAccessibleName(
      /task TASK-1.*NEXUS Tasks/,
    );
    expect(within(day(today)).getByText(/Send invoice/)).toBeInTheDocument();
    expect(entry('Website')).toHaveAccessibleName(
      /project deadline.*NEXUS Projects/,
    );
    expect(day(today)).toHaveAttribute('aria-current', 'date');
    expect(
      screen.getByRole('link', { name: 'Calendar', current: 'page' }),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();
  });

  it('saves the zone of this device on the first visit, keeping the appearance', async () => {
    const api = setUp(null);

    await open();

    await waitFor(() =>
      expect(api.current?.preferences).toMatchObject({
        theme: 'system',
        accent: 'blue',
        timeZoneId: Intl.DateTimeFormat().resolvedOptions().timeZone,
      }),
    );
  });

  it('remembers the view and date, and keeps them in the address', async () => {
    setUp();
    const user = await open();

    await user.click(screen.getByRole('button', { name: 'Week' }));
    await user.click(screen.getByRole('button', { name: 'Next week' }));

    const location = () => screen.getByTestId('location').textContent;
    expect(location()).toContain('view=week&date=2026-12-30');
    await user.click(screen.getByRole('link', { name: 'Home' }));
    await user.click(
      within(screen.getByRole('navigation', { name: 'Primary' })).getByRole(
        'link',
        { name: 'Calendar' },
      ),
    );

    await screen.findByRole('grid', { name: 'Week' });
    await waitFor(() =>
      expect(location()).toContain('view=week&date=2026-12-30'),
    );
    await user.click(screen.getByRole('button', { name: 'Today' }));
    expect(location()).toContain(`date=${today}`);
  });

  it('shows only so many entries on a day, and the rest on the day view', async () => {
    const api = setUp();
    for (const title of ['One', 'Two', 'Three', 'Four', 'Five']) {
      api.calendar.addEvent(owner, {
        title,
        startDate: today,
        endDate: '2026-12-24',
      });
    }
    const user = await open();

    await user.click(
      await screen.findByRole('button', { name: /2 more.*open the day/ }),
    );

    expect(
      await screen.findByRole('grid', { name: 'Day' }),
    ).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /all day/ })).toHaveLength(5);
  });

  it('hides a calendar without reading the entries again, and puts it back if saving fails', async () => {
    const api = setUp();
    seed(api);
    const user = await open();
    await findEntry('Design review');
    const reads = itemReads(api);

    await user.click(screen.getByRole('checkbox', { name: 'NEXUS Personal' }));

    expect(screen.queryByText('Design review')).not.toBeInTheDocument();
    await waitFor(() =>
      expect(api.calendar.calendarsOf(owner)[0]!.isVisible).toBe(false),
    );
    expect(itemReads(api)).toBe(reads);

    api.once('PUT', /^\/api\/v1\/calendars\//, () => {
      throw new TypeError('Failed to fetch');
    });
    await user.click(screen.getByRole('checkbox', { name: 'NEXUS Tasks' }));

    expect(
      await screen.findByText('The calendar setting could not be saved.'),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(
        screen.getByRole('checkbox', { name: 'NEXUS Tasks' }),
      ).toBeChecked(),
    );
  });

  it('says when a period is empty and when it cannot be loaded', async () => {
    const api = setUp();
    api.once('GET', /^\/api\/v1\/calendar\/items/, () => {
      throw new TypeError('Failed to fetch');
    });
    const user = userEvent.setup();
    renderApp('/calendar');

    await user.click(await screen.findByRole('button', { name: 'Try again' }));

    expect(
      await screen.findByText(/Nothing scheduled this month/),
    ).toBeInTheDocument();
  });
});

describe('creating and editing events', () => {
  it('creates an event from a day with the keyboard', async () => {
    const api = setUp();
    const user = await open();
    await screen.findByText(/Nothing scheduled/);

    day(today).focus();
    await user.keyboard('{ArrowRight}');
    expect(day('2026-12-24')).toHaveFocus();
    await user.keyboard('{Enter}');

    const dialog = await screen.findByRole('dialog', { name: 'New event' });
    expect(within(dialog).getByLabelText('Start date')).toHaveValue(
      '2026-12-24',
    );
    // The next whole hour, lasting one hour.
    expect(within(dialog).getByLabelText('Start time')).toHaveValue('11:00');
    expect(within(dialog).getByLabelText('End time')).toHaveValue('12:00');
    await expectNoAccessibilityViolations();
    await user.type(within(dialog).getByLabelText(/^Title/), 'Planning');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create event' }),
    );

    expect(await findEntry('Planning')).toHaveFocus();
    expect(api.calendar.events[0]).toMatchObject({
      title: 'Planning',
      startLocal: '2026-12-24T11:00',
      endLocal: '2026-12-24T12:00',
      timeZoneId: 'Europe/London',
    });
    expect(screen.getByText('Created Planning.')).toBeInTheDocument();
  });

  it('checks the fields, links each problem to its field and focuses the first', async () => {
    const api = setUp();
    const user = await open();
    await user.click(
      within(
        screen.getByRole('complementary', { name: 'Calendars' }),
      ).getByRole('button', { name: 'Create event' }),
    );
    const dialog = await screen.findByRole('dialog', { name: 'New event' });

    const endTime = within(dialog).getByLabelText('End time');
    await user.clear(endTime);
    await user.type(endTime, '09:00');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create event' }),
    );

    const title = within(dialog).getByLabelText(/^Title/);
    expect(title).toHaveAccessibleDescription('Enter a title.');
    await waitFor(() => expect(title).toHaveFocus());
    await user.type(title, 'x');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create event' }),
    );
    expect(endTime).toHaveAccessibleDescription(
      'The end must be after the start.',
    );
    expect(api.matching('POST', /calendar\/events$/)).toHaveLength(0);
  });

  it('hides the times of an all-day event and sends an exclusive end', async () => {
    const api = setUp();
    const user = await open(`/calendar?view=week&date=${today}`);
    await user.click(
      screen.getByRole('gridcell', { name: `${fullDate(today)}, all day` }),
    );
    const dialog = await screen.findByRole('dialog', { name: 'New event' });

    expect(within(dialog).getByLabelText('All day')).toBeChecked();
    expect(within(dialog).queryByLabelText('Start time')).toBeNull();
    await user.type(within(dialog).getByLabelText(/^Title/), 'Holiday');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create event' }),
    );

    await waitFor(() =>
      expect(api.calendar.events[0]).toMatchObject({
        allDay: true,
        startDate: today,
        endDate: '2026-12-24',
      }),
    );
  });

  it('notes a time that the clocks skip', async () => {
    setUp();
    const user = await open();
    day('2026-12-28').focus();
    await user.keyboard('{Enter}');
    const dialog = await screen.findByRole('dialog', { name: 'New event' });

    const date = within(dialog).getByLabelText('Start date');
    await user.clear(date);
    await user.type(date, '2027-03-28');
    const time = within(dialog).getByLabelText('Start time');
    await user.clear(time);
    await user.type(time, '01:30');

    expect(
      within(dialog).getByText(/01:30 does not exist on 2027-03-28/),
    ).toBeInTheDocument();
  });

  it('asks before discarding what was typed', async () => {
    setUp();
    const user = await open();
    day(today).focus();
    await user.keyboard('{Enter}');
    const dialog = await screen.findByRole('dialog', { name: 'New event' });
    await user.type(within(dialog).getByLabelText(/^Title/), 'Draft');

    await user.keyboard('{Escape}');

    const confirm = await screen.findByRole('dialog', {
      name: 'Discard changes?',
    });
    await user.click(
      within(confirm).getByRole('button', { name: 'Discard changes' }),
    );
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('shows an event, edits it, and deletes it after asking', async () => {
    const api = setUp();
    seed(api);
    const user = await open();

    await user.click(await findEntry('Design review'));
    const details = await screen.findByRole('dialog', {
      name: 'Design review',
    });
    expect(
      await within(details).findByText('NEXUS Personal'),
    ).toBeInTheDocument();
    await expectNoAccessibilityViolations();
    await user.click(within(details).getByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('dialog', { name: 'Edit event' });
    expect(within(editor).getByLabelText('Calendar')).toBeDisabled();
    await user.type(within(editor).getByLabelText('Location'), 'Room 4');
    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );
    await waitFor(() =>
      expect(api.calendar.events[0]!.location).toBe('Room 4'),
    );

    await user.click(await findEntry('Design review'));
    await user.click(await screen.findByRole('button', { name: 'Delete' }));
    const confirm = await screen.findByRole('dialog', {
      name: 'Delete event?',
    });
    await user.click(
      within(confirm).getByRole('button', { name: 'Delete event' }),
    );

    await waitFor(() => expect(api.calendar.events).toHaveLength(0));
    expect(
      await screen.findByText('Deleted Design review.'),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.queryByText('Design review')).not.toBeInTheDocument(),
    );
  });

  it('keeps what was typed when the event changed elsewhere', async () => {
    const api = setUp();
    const { review } = seed(api);
    const user = await open();
    await user.click(await findEntry('Design review'));
    await user.click(await screen.findByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('dialog', { name: 'Edit event' });
    api.calendar.touch(review);

    await user.type(within(editor).getByLabelText('Location'), 'Room 4');
    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );

    expect(
      await within(editor).findByText(/changed elsewhere/),
    ).toBeInTheDocument();
    expect(within(editor).getByLabelText('Location')).toHaveValue('Room 4');
    await user.click(
      within(editor).getByRole('button', { name: 'Load the latest version' }),
    );
    await waitFor(() =>
      expect(within(editor).getByLabelText('Location')).toHaveValue(''),
    );
  });
});

describe('task and project entries', () => {
  it.each([
    ['Send invoice', 'Open task', /^\/tasks\//],
    ['Website', 'Open project', /^\/projects\//],
  ])(
    'opens %s from its details, which offer no delete',
    async (title, link, path) => {
      const api = setUp();
      seed(api);
      const user = await open();

      await user.click(await findEntry(title));
      const details = await screen.findByRole('dialog', { name: title });

      expect(
        within(details).queryByRole('button', { name: 'Delete' }),
      ).toBeNull();
      await user.click(within(details).getByRole('link', { name: link }));
      expect(screen.getByTestId('location').textContent).toMatch(path);
    },
  );
});

describe('moving entries with the keyboard', () => {
  it('moves a task, a project and an event by a day', async () => {
    const api = setUp();
    const { task, project } = seed(api);
    const user = await open();

    (await findEntry('Send invoice')).focus();
    await user.keyboard('{Alt>}{ArrowRight}{/Alt}');
    await waitFor(() => expect(task.dueDate).toBe('2026-12-24'));
    expect(entry('Send invoice')).toHaveFocus();
    // A second move is made over the version that the first returned.
    await user.keyboard('{Alt>}{ArrowRight}{/Alt}');
    await waitFor(() => expect(task.dueDate).toBe('2026-12-25'));

    entry('Website').focus();
    await user.keyboard('{Alt>}{ArrowLeft}{/Alt}');
    await waitFor(() => expect(project.targetDate).toBe('2026-12-28'));

    entry('Design review').focus();
    await user.keyboard('{Alt>}{ArrowLeft}{/Alt}');
    await waitFor(() =>
      expect(api.calendar.events[0]!.startLocal).toBe('2026-12-22T14:00'),
    );
    expect(
      await screen.findByText(
        `Moved Design review to ${fullDate('2026-12-22')}, 14:00.`,
      ),
    ).toBeInTheDocument();
  });

  it('moves and resizes a timed event by a quarter of an hour in the week view', async () => {
    const api = setUp();
    seed(api);
    const user = await open(`/calendar?view=week&date=${today}`);

    (await findEntry('Design review')).focus();
    await user.keyboard('{Alt>}{ArrowDown}{/Alt}');
    await waitFor(() =>
      expect(api.calendar.events[0]!.startLocal).toBe(`${today}T14:15`),
    );
    await user.keyboard('{Alt>}{Shift>}{ArrowDown}{/Shift}{/Alt}');
    await waitFor(() =>
      expect(api.calendar.events[0]!.endLocal).toBe(`${today}T15:00`),
    );
    expect(entry('Design review')).toHaveFocus();
  });

  it('refuses to give a task a time, and says why', async () => {
    const api = setUp();
    const { task } = seed(api);
    const user = await open(`/calendar?view=week&date=${today}`);

    (await findEntry('Send invoice')).focus();
    await user.keyboard('{Alt>}{ArrowDown}{/Alt}');

    expect(screen.getByRole('alert')).toHaveTextContent(
      'A task has a due date and no time.',
    );
    expect(task.dueDate).toBe(today);
  });

  it('puts an entry back when it changed elsewhere', async () => {
    const api = setUp();
    const { task } = seed(api);
    const user = await open();
    (await findEntry('Send invoice')).focus();
    api.modules.touch(task);

    await user.keyboard('{Alt>}{ArrowRight}{/Alt}');

    expect(
      await screen.findByText(/This task changed elsewhere/),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(within(day(today)).getByText(/Send invoice/)).toBeInTheDocument(),
    );
  });
});

describe('repeating events', () => {
  /** Stand-up on the Wednesdays of 16, 23 and 30 December and 6 January. */
  function series(api: FakeApi) {
    return api.calendar.addEvent(owner, {
      title: 'Stand-up',
      startLocal: '2026-12-16T09:00',
      endLocal: '2026-12-16T09:15',
      recurrence: {
        frequency: 'weekly',
        interval: 1,
        weekdays: ['we'],
        monthlyMode: null,
        until: '2027-01-06',
      },
    });
  }

  const occurrences = () =>
    screen.getAllByRole('button', { name: /Stand-up,/ });
  const scope = (name: string) => screen.getByRole('radio', { name });
  const onDay = (date: string) =>
    within(day(date)).getByRole('button', { name: /,.*repeats/ });

  it('creates one with a preview of what the rule means', async () => {
    const api = setUp();
    const user = await open();
    day(today).focus();
    await user.keyboard('{Enter}');
    const dialog = await screen.findByRole('dialog', { name: 'New event' });
    await user.type(within(dialog).getByLabelText(/^Title/), 'Stand-up');

    await user.selectOptions(within(dialog).getByLabelText('Repeat'), 'weekly');
    expect(
      within(dialog).getByRole('button', { name: 'Wednesday' }),
    ).toHaveAttribute('aria-pressed', 'true');
    await user.selectOptions(within(dialog).getByLabelText('Ends'), 'after');
    const times = within(dialog).getByLabelText('Times');
    await user.clear(times);
    await user.type(times, '3');

    expect(
      within(dialog).getAllByText(/^Every week on Wednesday, 3 times/).length,
    ).toBeGreaterThan(0);
    expect(within(dialog).getAllByRole('listitem')).toHaveLength(3);
    await expectNoAccessibilityViolations();
    await user.click(
      within(dialog).getByRole('button', { name: 'Create event' }),
    );

    await waitFor(() => expect(occurrences()).toHaveLength(3));
    expect(api.calendar.events[0]!.recurrence).toMatchObject({
      frequency: 'weekly',
      weekdays: ['we'],
      until: '2027-01-06',
    });
  });

  it('asks which occurrences before saving, and cancelling changes nothing', async () => {
    const api = setUp();
    series(api);
    const user = await open();
    await waitFor(() => expect(occurrences()).toHaveLength(4));

    await user.click(onDay('2026-12-30'));
    const details = await screen.findByRole('dialog', { name: 'Stand-up' });
    expect(
      await within(details).findByText(/^Every week on Wednesday, until/),
    ).toBeInTheDocument();
    await user.click(within(details).getByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('dialog', { name: 'Edit event' });
    await user.type(within(editor).getByLabelText('Location'), 'Room 4');
    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );

    let question = await screen.findByRole('dialog', {
      name: 'Save “Stand-up”',
    });
    expect(scope('This occurrence')).toBeChecked();
    await expectNoAccessibilityViolations();
    await user.click(within(question).getByRole('button', { name: 'Cancel' }));
    expect(api.matching('PUT', /calendar\/events/)).toHaveLength(0);
    expect(within(editor).getByLabelText('Location')).toHaveValue('Room 4');

    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );
    question = await screen.findByRole('dialog', { name: 'Save “Stand-up”' });
    await user.click(within(question).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(api.calendar.exceptions).toHaveLength(1));
    expect(api.calendar.exceptions[0]).toMatchObject({
      key: '2026-12-30T09:00',
      values: { location: 'Room 4' },
    });
    expect(api.matching('PUT', /scope=occurrence/)[0]!.body).not.toHaveProperty(
      'recurrence',
    );
  });

  it('cannot change the rule of one occurrence, and warns before resetting changes', async () => {
    const api = setUp();
    const event = series(api);
    api.calendar.exceptions.push({
      eventId: event.id,
      key: '2027-01-06T09:00',
      cancelled: false,
      values: { title: 'Special' },
    });
    const user = await open();
    await waitFor(() => expect(occurrences()).toHaveLength(3));
    await user.click(onDay('2026-12-30'));
    await user.click(await screen.findByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('dialog', { name: 'Edit event' });

    for (const [label, value] of [
      ['Start time', '10:00'],
      ['End time', '10:15'],
    ] as const) {
      const time = within(editor).getByLabelText(label);
      await user.clear(time);
      await user.type(time, value);
    }
    await user.selectOptions(within(editor).getByLabelText('Ends'), 'never');
    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );
    const question = await screen.findByRole('dialog', {
      name: 'Save “Stand-up”',
    });
    expect(screen.queryByRole('radio', { name: 'This occurrence' })).toBeNull();
    await user.click(scope('All occurrences'));
    await user.click(within(question).getByRole('button', { name: 'Save' }));

    let warning = await screen.findByRole('dialog', {
      name: 'Reset changed occurrences?',
    });
    expect(warning).toHaveTextContent(
      'does not fit 1 occurrence that you changed or deleted on its own',
    );
    expect(within(warning).getByRole('listitem')).toHaveTextContent(
      /6 January 2027: “Special” will lose the changes made to it alone/,
    );
    await expectNoAccessibilityViolations();
    // Cancelling saves nothing, and leaves what was typed.
    await user.click(within(warning).getByRole('button', { name: 'Cancel' }));
    expect(api.matching('PUT', /calendar\/events/)).toHaveLength(1);
    expect(api.matching('PUT', /preview=true/)).toHaveLength(1);
    expect(api.calendar.exceptions).toHaveLength(1);
    expect(api.calendar.events[0]!.startLocal).toBe('2026-12-16T09:00');
    expect(within(editor).getByLabelText('Start time')).toHaveValue('10:00');

    await user.click(
      within(editor).getByRole('button', { name: 'Save changes' }),
    );
    const again = await screen.findByRole('dialog', {
      name: 'Save “Stand-up”',
    });
    await user.click(scope('All occurrences'));
    await user.click(within(again).getByRole('button', { name: 'Save' }));
    warning = await screen.findByRole('dialog', {
      name: 'Reset changed occurrences?',
    });
    await user.click(
      within(warning).getByRole('button', { name: 'Save and reset' }),
    );
    await waitFor(() =>
      expect(api.calendar.events[0]!.startLocal).toBe('2026-12-16T10:00'),
    );
  });

  it('deletes one occurrence, then this and following, naming what goes', async () => {
    const api = setUp();
    series(api);
    const user = await open();
    await waitFor(() => expect(occurrences()).toHaveLength(4));

    async function remove(date: string, which: string) {
      await user.click(onDay(date));
      await user.click(await screen.findByRole('button', { name: 'Delete' }));
      const question = await screen.findByRole('dialog', {
        name: 'Delete “Stand-up”',
      });
      await user.click(scope(which));
      await user.click(
        within(question).getByRole('button', { name: 'Delete' }),
      );
      const confirm = await screen.findByRole('dialog', {
        name: 'Delete event?',
      });
      expect(confirm).toHaveTextContent(`${which} of “Stand-up”`);
      await user.click(
        within(confirm).getByRole('button', { name: 'Delete event' }),
      );
    }

    await remove('2026-12-30', 'This occurrence');
    await waitFor(() => expect(occurrences()).toHaveLength(3));
    await remove('2027-01-06', 'This and following occurrences');
    await waitFor(() => expect(occurrences()).toHaveLength(2));
    expect(api.calendar.events[0]!.recurrence!.until).toBe('2027-01-05');
  });

  it('asks which occurrences a keyboard move is for, and keeps focus on the entry', async () => {
    const api = setUp();
    series(api);
    const user = await open();
    await waitFor(() => expect(occurrences()).toHaveLength(4));

    onDay('2026-12-30').focus();
    await user.keyboard('{Alt>}{ArrowRight}{/Alt}');
    let question = await screen.findByRole('dialog', {
      name: 'Move “Stand-up”',
    });
    // Nothing moves until the question is answered.
    expect(api.matching('POST', /reschedule/)).toHaveLength(0);
    await user.click(within(question).getByRole('button', { name: 'Move' }));

    await waitFor(() => expect(api.calendar.exceptions).toHaveLength(1));
    await waitFor(() =>
      expect(
        within(day('2026-12-31')).getByRole('button', { name: /Stand-up,/ }),
      ).toHaveFocus(),
    );

    onDay('2027-01-06').focus();
    await user.keyboard('{Alt>}{ArrowRight}{/Alt}');
    question = await screen.findByRole('dialog', { name: 'Move “Stand-up”' });
    await user.click(scope('All occurrences'));
    await user.click(within(question).getByRole('button', { name: 'Move' }));
    const warning = await screen.findByRole('dialog', {
      name: 'Reset changed occurrences?',
    });
    await user.click(
      within(warning).getByRole('button', { name: 'Move and reset' }),
    );

    await waitFor(() =>
      expect(api.calendar.events[0]!.startLocal).toBe('2026-12-17T09:00'),
    );
  });
});

describe('the keyboard in the grid', () => {
  it('moves by slots, weeks and periods', async () => {
    setUp();
    const user = await open(`/calendar?view=week&date=${today}`);

    slot(today, '09:00').focus();
    await user.keyboard('{ArrowDown}{ArrowRight}');
    expect(slot('2026-12-24', '09:15')).toHaveFocus();
    await user.keyboard('{Home}');
    expect(slot('2026-12-21', '09:15')).toHaveFocus();
    await user.keyboard('{ArrowLeft}');
    expect(
      await screen.findByRole('gridcell', {
        name: `${fullDate('2026-12-20')}, 09:15`,
      }),
    ).toHaveFocus();
    await user.keyboard('{PageDown}');
    await waitFor(() => expect(slot('2026-12-27', '09:15')).toHaveFocus());
  });
});

describe('calendar settings', () => {
  it('changes the time zone and keeps the appearance', async () => {
    const api = setUp();
    const user = userEvent.setup();
    renderApp('/calendar/settings');

    await user.selectOptions(
      await screen.findByLabelText('Time zone'),
      'Asia/Tokyo',
    );
    await expectNoAccessibilityViolations();
    await user.click(screen.getByRole('button', { name: 'Save time zone' }));

    expect(
      await screen.findByText('Time zone saved: Asia/Tokyo.'),
    ).toBeInTheDocument();
    expect(api.current?.preferences).toEqual({
      theme: 'system',
      accent: 'blue',
      timeZoneId: 'Asia/Tokyo',
    });
  });
});

describe('signing out', () => {
  it('removes what the calendar kept in the browser', async () => {
    setUp();
    const user = await open(`/calendar?view=day&date=${today}`);
    const key = `nexus.calendar.${owner}`;
    await waitFor(() =>
      expect(window.localStorage.getItem(key)).not.toBeNull(),
    );

    await user.click(screen.getByRole('button', { name: /Account/ }));
    await user.click(screen.getByRole('button', { name: /Sign out/ }));

    await waitFor(() => expect(window.localStorage.getItem(key)).toBeNull());
  });
});
