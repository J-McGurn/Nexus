import { expect, test, type Page } from '@playwright/test';
import { create } from './modules';
import { register, uniqueEmail } from './support';

test.use({ timezoneId: 'Europe/London', locale: 'en-GB' });

const entry = (page: Page, title: string) =>
  page.getByRole('button', { name: new RegExp(`${title},`) });

// A day in the current week, so that the month and week views both show it.
function today(): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/London',
  }).format(new Date());
}

const plus = (date: string, days: number) =>
  new Date(Date.parse(`${date}T00:00:00Z`) + days * 86_400_000)
    .toISOString()
    .slice(0, 10);

test('events and task dates are saved by the real API, and stay with their owner', async ({
  page,
  browser,
}) => {
  await register(page, uniqueEmail('calendar'));
  const day = today();
  const task = await create(page, 'tasks', {
    title: 'Send invoice',
    dueDate: day,
  });

  await page.goto(`/calendar?view=month&date=${day}`);
  await expect(entry(page, 'Send invoice')).toBeVisible();
  // The first visit stores the zone of this device.
  await expect
    .poll(async () => {
      const response = await page.request.get('/api/v1/me/preferences');
      return ((await response.json()) as { timeZoneId: string | null })
        .timeZoneId;
    })
    .toBe('Europe/London');

  await page
    .getByRole('complementary', { name: 'Calendars' })
    .getByRole('button', { name: 'Create event' })
    .click();
  const dialog = page.getByRole('dialog', { name: 'New event' });
  await dialog.getByLabel(/^Title/).fill('Design review');
  await dialog.getByLabel('Start time').fill('09:00');
  await dialog.getByRole('button', { name: 'Create event' }).click();
  await expect(entry(page, 'Design review')).toBeFocused();

  await page.keyboard.press('Alt+ArrowRight');
  await expect(page.getByRole('status').first()).toContainText(
    'Moved Design review',
  );
  // A second move goes over the version that the first one returned.
  await page.keyboard.press('Alt+ArrowRight');
  await entry(page, 'Send invoice').focus();
  await page.keyboard.press('Alt+ArrowRight');
  await expect
    .poll(async () => {
      const response = await page.request.get(`/api/v1/tasks/${task.id}`);
      return ((await response.json()) as { dueDate: string }).dueDate;
    })
    .toBe(plus(day, 1));

  await page.getByRole('checkbox', { name: 'NEXUS Tasks' }).uncheck();
  await expect(entry(page, 'Send invoice')).toBeHidden();
  await page.waitForLoadState('networkidle');
  await page.reload();
  await expect(entry(page, 'Design review')).toHaveAccessibleName(
    new RegExp(`${new Date(`${plus(day, 2)}T00:00:00Z`).getUTCDate()} `),
  );
  await expect(
    page.getByRole('checkbox', { name: 'NEXUS Tasks' }),
  ).not.toBeChecked();

  const other = await browser.newContext({
    timezoneId: 'Europe/London',
    locale: 'en-GB',
  });
  const stranger = await other.newPage();
  await register(stranger, uniqueEmail('calendar-other'));
  await stranger.goto(`/calendar?view=month&date=${day}`);
  await expect(stranger.getByRole('grid', { name: 'Month' })).toBeVisible();
  await expect(entry(stranger, 'Design review')).toHaveCount(0);
  await expect(entry(stranger, 'Send invoice')).toHaveCount(0);
  expect(
    (await stranger.request.get(`/api/v1/tasks/${task.id}`)).status(),
  ).toBe(404);
  await other.close();
});

test('a repeating event is changed one occurrence at a time, from one on, and deleted', async ({
  page,
}) => {
  await register(page, uniqueEmail('series'));
  // A Monday well in the future, so that the month shows five weeks of it whenever this runs.
  const month = '2027-03';
  await page.goto(`/calendar?view=month&date=${month}-01`);

  const occurrences = (title: string) => entry(page, title);
  const day = (number: number) =>
    page.getByRole('gridcell', {
      name: new RegExp(` ${number} March 2027, \\d+ entr`),
    });
  const answer = async (question: string, scope: string, button: string) => {
    const dialog = page.getByRole('dialog', { name: question });
    await dialog.getByRole('radio', { name: scope }).check();
    await dialog.getByRole('button', { name: button }).click();
  };
  const editFrom = async (number: number, title: string) => {
    await day(number)
      .getByRole('button', { name: new RegExp(`${title},`) })
      .click();
    await page
      .getByRole('dialog', { name: title })
      .getByRole('button', { name: 'Edit' })
      .click();
    return page.getByRole('dialog', { name: 'Edit event' });
  };

  await day(1).click();
  const dialog = page.getByRole('dialog', { name: 'New event' });
  await dialog.getByLabel(/^Title/).fill('Stand-up');
  await dialog.getByLabel('Start time').fill('09:00');
  await dialog.getByLabel('Repeat', { exact: true }).selectOption('weekly');
  await dialog.getByLabel('Ends').selectOption('after');
  await dialog.getByLabel('Times').fill('4');
  await dialog.getByRole('button', { name: 'Create event' }).click();
  await expect(occurrences('Stand-up')).toHaveCount(4);

  let editor = await editFrom(8, 'Stand-up');
  await editor.getByLabel(/^Title/).fill('Retro');
  await editor.getByRole('button', { name: 'Save changes' }).click();
  await answer('Save “Stand-up”', 'This occurrence', 'Save');
  await expect(occurrences('Retro')).toHaveCount(1);
  await expect(occurrences('Stand-up')).toHaveCount(3);

  editor = await editFrom(15, 'Stand-up');
  await editor.getByLabel(/^Title/).fill('Sync');
  await editor.getByRole('button', { name: 'Save changes' }).click();
  await answer('Save “Stand-up”', 'This and following occurrences', 'Save');
  await expect(occurrences('Sync')).toHaveCount(2);
  await expect(occurrences('Stand-up')).toHaveCount(1);

  await page.reload();
  await expect(occurrences('Sync')).toHaveCount(2);
  await day(15).getByRole('button', { name: /Sync,/ }).click();
  await page
    .getByRole('dialog', { name: 'Sync' })
    .getByRole('button', { name: 'Delete' })
    .click();
  await answer('Delete “Sync”', 'All occurrences', 'Delete');
  await page
    .getByRole('dialog', { name: 'Delete event?' })
    .getByRole('button', { name: 'Delete event' })
    .click();
  await expect(occurrences('Sync')).toHaveCount(0);
  await expect(occurrences('Stand-up')).toHaveCount(1);
  await expect(occurrences('Retro')).toHaveCount(1);
});
