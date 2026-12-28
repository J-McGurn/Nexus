import { expect, test, type Locator, type Page } from '@playwright/test';
import { FakeModules } from '../src/test/fakeModules';
import {
  accessibilityViolations,
  saveAppearance,
  scrollsSideways,
  stubbedUser,
  stubCalendar,
  type Theme,
} from './support';

const me = stubbedUser.id;

test.use({ timezoneId: 'Europe/London', locale: 'en-GB' });

test.beforeEach(async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-23T10:20:00Z'));
});

/** A cell of the month, or with a time or "all day", of the week or day. */
const cell = (page: Page, day: number, part?: string) =>
  page.getByRole('gridcell', {
    name: new RegExp(
      part
        ? ` ${day} December 2026, ${part}`
        : ` ${day} December 2026, \\d+ entr`,
    ),
  });
// An entry's name begins with what it shows: its time or key, then its title.
const entry = (page: Page, title: string) =>
  page.getByRole('button', { name: new RegExp(`${title},`) });

async function centre(locator: Locator) {
  const box = (await locator.boundingBox())!;
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
}

async function drag(
  page: Page,
  from: { x: number; y: number },
  to: { x: number; y: number },
) {
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps: 12 });
  await page.mouse.up();
}

test('creates an event from a slot, drags and resizes it, and comes back to the same place', async ({
  page,
}) => {
  const calendar = await stubCalendar(page);
  await page.goto('/calendar');
  await expect(page.getByRole('grid', { name: 'Month' })).toBeVisible();

  await page.getByRole('combobox', { name: 'View' }).selectOption('Week');
  await cell(page, 23, '09:00').click();
  const dialog = page.getByRole('dialog', { name: 'New event' });
  await expect(dialog.getByLabel(/^Title/)).toBeFocused();
  await expect(dialog.getByLabel('Start time')).toHaveValue('09:00');
  await dialog.getByLabel(/^Title/).fill('Design review');
  await dialog.getByRole('button', { name: 'Create event' }).click();
  await expect(entry(page, 'Design review')).toBeFocused();

  // To the next day, an hour later.
  const start = await centre(entry(page, 'Design review'));
  const next = await centre(cell(page, 24, '09:00'));
  await drag(page, start, { x: next.x, y: start.y + 48 });
  await expect
    .poll(() => calendar.events[0]!.startLocal)
    .toBe('2026-12-24T10:00');
  expect(calendar.events[0]!.endLocal).toBe('2026-12-24T11:00');
  await expect(page.getByRole('status').first()).toContainText(
    'Moved Design review',
  );

  const handle = await centre(page.locator('.cal-resize--bottom'));
  await drag(page, handle, { x: handle.x, y: handle.y + 24 });
  await expect
    .poll(() => calendar.events[0]!.endLocal)
    .toBe('2026-12-24T11:30');

  await page.reload();
  await expect(page.getByRole('grid', { name: 'Week' })).toBeVisible();
  await expect(page).toHaveURL(/view=week&date=2026-12-23/);
  await expect(entry(page, 'Design review')).toBeVisible();

  // The stored view and date are used when the address has none.
  await page.goto('/calendar');
  await expect(page).toHaveURL(/view=week&date=2026-12-23/);
});

test('moves entries with the keyboard, and drags a task to another date', async ({
  page,
}) => {
  // Tall enough for the whole month, so that a drag does not reach an edge and scroll the page.
  await page.setViewportSize({ width: 1280, height: 1200 });
  const modules = new FakeModules();
  const task = modules.addTask(me, {
    title: 'Send invoice',
    dueDate: '2026-12-22',
  });
  const calendar = await stubCalendar(page, modules);
  calendar.addEvent(me, {
    title: 'Stand-up',
    startLocal: '2026-12-23T09:00',
    endLocal: '2026-12-23T09:15',
  });
  await page.goto('/calendar?view=month&date=2026-12-23');

  // A key press from a test does not reach Chrome's own shortcuts, so whether Alt+Left goes back cannot be tried
  // here. What the page controls is that it cancels the key, which is what stops Chrome.
  await page.evaluate(() => {
    const pressed: KeyboardEvent[] = [];
    Object.assign(window, { pressed });
    // Taken on the way down, because the entry stops the event there, and read afterwards.
    window.addEventListener(
      'keydown',
      (event) => {
        if (event.key === 'ArrowLeft') pressed.push(event);
      },
      true,
    );
  });
  const cancelled = () =>
    page.evaluate(() =>
      (window as unknown as { pressed: KeyboardEvent[] }).pressed.map(
        (event) => event.defaultPrevented,
      ),
    );

  await page.getByRole('heading', { level: 2, name: /December/ }).click();
  await page.keyboard.press('Alt+ArrowLeft');
  expect(await cancelled()).toEqual([false]);

  await entry(page, 'Stand-up').focus();
  await page.keyboard.press('Alt+ArrowLeft');
  expect(await cancelled()).toEqual([false, true]);
  await expect
    .poll(() => calendar.events[0]!.startLocal)
    .toBe('2026-12-22T09:00');
  await expect(entry(page, 'Stand-up')).toBeFocused();

  // Along the same week, so that the page does not scroll during the drag.
  const from = await centre(entry(page, 'Send invoice'));
  await drag(page, from, await centre(cell(page, 25)));
  await expect.poll(() => task.dueDate).toBe('2026-12-25');
  await expect(cell(page, 25).getByText(/Send invoice/)).toBeVisible();

  await page.goto('/calendar?view=week&date=2026-12-23');
  const due = await centre(entry(page, 'Send invoice'));
  await drag(page, due, { x: due.x, y: due.y + 200 });
  await expect(page.getByRole('alert')).toContainText(
    'A task has a due date and no time.',
  );
  expect(task.dueDate).toBe('2026-12-25');
});

test('opens a task from the calendar, and shows its new date', async ({
  page,
}) => {
  const modules = new FakeModules();
  modules.addTask(me, { title: 'Send invoice', dueDate: '2026-12-23' });
  await stubCalendar(page, modules);
  await page.goto('/calendar?view=month&date=2026-12-23');

  await entry(page, 'Send invoice').click();
  const details = page.getByRole('dialog', { name: 'Send invoice' });
  await details.getByRole('link', { name: 'Open task' }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Send invoice' }),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Edit' }).click();
  const editor = page.getByRole('dialog', { name: 'Edit task' });
  await editor.getByLabel('Due date').fill('2026-12-28');
  await editor.getByRole('button', { name: 'Save changes' }).click();
  await expect(editor).toBeHidden();

  await page.goBack();
  await expect(cell(page, 28).getByText(/Send invoice/)).toBeVisible();
});

test('drags one occurrence of a repeating event, after asking which', async ({
  page,
}) => {
  const calendar = await stubCalendar(page);
  calendar.addEvent(me, {
    title: 'Stand-up',
    startLocal: '2026-12-21T09:00',
    endLocal: '2026-12-21T09:30',
    recurrence: {
      frequency: 'daily',
      interval: 1,
      weekdays: [],
      monthlyMode: null,
      until: '2026-12-23',
    },
  });
  await page.goto('/calendar?view=week&date=2026-12-23');
  const occurrences = entry(page, 'Stand-up');
  await expect(occurrences).toHaveCount(3);

  // The one on the Tuesday, wherever it comes to be in the page.
  const tuesday = page.locator('[data-entry-date="2026-12-22"]');
  const start = await centre(tuesday);
  const question = page.getByRole('dialog', { name: 'Move “Stand-up”' });
  await drag(page, start, { x: start.x, y: start.y + 96 });
  await expect(
    question.getByRole('radio', { name: 'This occurrence' }),
  ).toBeChecked();
  expect(await accessibilityViolations(page)).toEqual([]);
  await question.getByRole('button', { name: 'Cancel' }).click();
  expect(calendar.exceptions).toHaveLength(0);

  await drag(page, start, { x: start.x, y: start.y + 96 });
  await question.getByRole('button', { name: 'Move' }).click();
  await expect.poll(() => calendar.exceptions.length).toBe(1);
  expect(calendar.exceptions[0]!.values.startLocal).toBe('2026-12-22T11:00');
  await expect(tuesday).toBeFocused();

  await tuesday.click();
  const details = page.getByRole('dialog', { name: 'Stand-up' });
  await expect(details.getByText(/^Every day, until/)).toBeVisible();
  await details.getByRole('button', { name: 'Edit' }).click();
  const editor = page.getByRole('dialog', { name: 'Edit event' });
  await expect(editor.getByLabel('Repeat', { exact: true })).toHaveValue(
    'daily',
  );
  expect(await accessibilityViolations(page)).toEqual([]);
});

test('names the days of the repeat rule in full, and is accessible', async ({
  page,
}) => {
  await stubCalendar(page);
  await page.goto('/calendar?view=month&date=2026-12-23');
  await cell(page, 23).click();
  const editor = page.getByRole('dialog', { name: 'New event' });
  await editor.getByLabel('Repeat', { exact: true }).selectOption('weekly');

  const monday = editor.getByRole('button', { name: 'Monday', exact: true });
  await monday.click();
  await expect(monday).toHaveAttribute('aria-pressed', 'true');
  await editor.getByLabel('Ends').selectOption('after');
  await expect(editor.getByRole('listitem')).toHaveCount(3);
  expect(await accessibilityViolations(page)).toEqual([]);
});

test('keeps a half-written event through Escape, however often it is pressed', async ({
  page,
}) => {
  await stubCalendar(page);
  await page.goto('/calendar?view=month&date=2026-12-23');
  await cell(page, 23).click();
  const editor = page.getByRole('dialog', { name: 'New event' });
  await editor.getByLabel(/^Title/).fill('Draft');
  const confirm = page.getByRole('dialog', { name: 'Discard changes?' });

  for (let round = 0; round < 3; round += 1) {
    await page.keyboard.press('Escape');
    await expect(confirm).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(confirm).toBeHidden();
    await expect(editor.getByLabel(/^Title/)).toHaveValue('Draft');
  }
});

test('works on a narrow screen: a drawer of calendars, and a day from the month', async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 720 });
  const calendar = await stubCalendar(page);
  calendar.addEvent(me, {
    title: 'Stand-up',
    startLocal: '2026-12-23T09:00',
    endLocal: '2026-12-23T09:15',
  });
  await page.goto('/calendar');
  const sidebar = page.getByRole('complementary', { name: 'Calendars' });
  await expect(page.getByRole('grid', { name: 'Month' })).toBeVisible();
  await expect(sidebar).toBeHidden();

  const toggle = page.getByRole('button', { name: 'Calendars' });
  await toggle.click();
  await expect(sidebar).toBeVisible();
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  await toggle.click();
  await expect(sidebar).toBeHidden();
  expect(await scrollsSideways(page)).toBe(false);

  await cell(page, 23).click();
  await expect(page.getByRole('grid', { name: 'Day' })).toBeVisible();
  await expect(entry(page, 'Stand-up')).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);
  await page.getByRole('combobox', { name: 'View' }).selectOption('Week');
  expect(await scrollsSideways(page)).toBe(false);
});

for (const theme of ['light', 'dark'] as Theme[]) {
  test(`has no accessibility violations in the ${theme} theme`, async ({
    page,
  }) => {
    await saveAppearance(page, { theme, accent: 'blue' });
    const modules = new FakeModules();
    modules.addTask(me, { title: 'Late', dueDate: '2026-12-21' });
    modules.addTask(me, {
      title: 'Done',
      dueDate: '2026-12-23',
      status: 'done',
    });
    modules.addProject(me, { name: 'Website', targetDate: '2026-12-24' });
    const calendar = await stubCalendar(page, modules);
    calendar.addEvent(me, {
      title: 'Design review',
      startLocal: '2026-12-23T09:00',
      endLocal: '2026-12-23T10:00',
    });

    for (const view of ['month', 'week', 'day']) {
      await page.goto(`/calendar?view=${view}&date=2026-12-23`);
      await expect(entry(page, 'Design review')).toBeVisible();
      expect(await accessibilityViolations(page), view).toEqual([]);
    }

    await entry(page, 'Design review').click();
    const details = page.getByRole('dialog', { name: 'Design review' });
    await expect(details.getByText('NEXUS Personal')).toBeVisible();
    expect(await accessibilityViolations(page), 'details').toEqual([]);
    await details.getByRole('button', { name: 'Edit' }).click();
    await expect(
      page.getByRole('dialog', { name: 'Edit event' }),
    ).toBeVisible();
    expect(await accessibilityViolations(page), 'editor').toEqual([]);
    await page.keyboard.press('Escape');

    await page.goto('/calendar/settings');
    await expect(page.getByLabel('Time zone')).toBeVisible();
    expect(await accessibilityViolations(page), 'settings').toEqual([]);
  });
}

test('shows a Google event as read only and says so when it is dragged', async ({
  page,
}) => {
  const calendar = await stubCalendar(page);
  const [work] = calendar.connectGoogle(me, 'Work');
  work!.isSelected = true;
  const event = calendar.addEvent(me, {
    title: 'Supplier call',
    calendarId: work!.id,
    startLocal: '2026-12-23T11:00',
    endLocal: '2026-12-23T12:00',
    origin: 'google',
  });
  await page.goto('/calendar?view=week&date=2026-12-23');

  await expect(page.getByRole('heading', { name: 'Google' })).toBeVisible();
  await expect(page.locator('.cal-resize')).toHaveCount(0);
  const start = await centre(entry(page, 'Supplier call'));
  await page.mouse.move(start.x, start.y);
  await page.mouse.down();
  await page.mouse.move(start.x, start.y + 48, { steps: 8 });
  await expect(page.locator('.cal-drag-label')).toContainText(
    'Google calendar “Work” is read-only in NEXUS.',
  );
  await page.mouse.up();

  await expect(page.getByRole('alert')).toContainText('read-only in NEXUS');
  expect(event.startLocal).toBe('2026-12-23T11:00');
  expect(await accessibilityViolations(page)).toEqual([]);
});

test('changes a Google event where the calendar may be changed, and deletes it', async ({
  page,
}) => {
  const calendar = await stubCalendar(page);
  const [work] = calendar.connectGoogle(me, 'Work');
  work!.isSelected = true;
  work!.canModify = true;
  const event = calendar.addEvent(me, {
    title: 'Supplier call',
    calendarId: work!.id,
    startLocal: '2026-12-23T11:00',
    endLocal: '2026-12-23T12:00',
    origin: 'google',
  });
  await page.goto('/calendar?view=week&date=2026-12-23');

  const start = await centre(entry(page, 'Supplier call'));
  await drag(page, start, { x: start.x, y: start.y + 48 });
  await expect.poll(() => event.startLocal).toBe('2026-12-23T12:00');

  await entry(page, 'Supplier call').click();
  const details = page.getByRole('dialog', { name: 'Supplier call' });
  await expect(details.getByRole('button', { name: 'Edit' })).toBeVisible();
  expect(await accessibilityViolations(page)).toEqual([]);
  await details.getByRole('button', { name: 'Delete' }).click();
  const confirm = page.getByRole('dialog', { name: 'Delete event?' });
  await expect(confirm).toContainText(
    'It will be deleted in Google Calendar too.',
  );
  await confirm.getByRole('button', { name: 'Delete event' }).click();
  await expect(entry(page, 'Supplier call')).toBeHidden();
});
