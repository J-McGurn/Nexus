import { expect, test, type Page } from '@playwright/test';
import { stubbedUser, stubModules } from './support';

const me = stubbedUser.id;
const summaries = (page: Page) =>
  page.getByRole('table', { name: 'Tasks' }).locator('td.column-wide a');
const header = (page: Page, name: string) =>
  page.getByRole('columnheader', { name });

test('sorts by each heading, filters, searches and pages', async ({ page }) => {
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Kitchen' });
  fake.addTask(me, {
    title: 'Beta tiles',
    projectId: project.id,
    priority: 4,
    dueDate: '2099-01-02',
  });
  fake.addTask(me, {
    title: 'Alpha paint',
    priority: 1,
    dueDate: '2099-01-03',
  });
  for (let i = 0; i < 55; i += 1) {
    fake.addTask(me, { title: `Zed ${String(i).padStart(2, '0')}` });
  }
  await page.goto('/tasks');

  await expect(page.getByText('57 tasks')).toBeVisible();
  await expect(header(page, 'Priority')).toHaveAttribute(
    'aria-sort',
    'ascending',
  );
  await expect(summaries(page).first()).toHaveText('Alpha paint');
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(page).toHaveURL(/page=2/);
  await expect(summaries(page)).toHaveCount(7);
  await expect(page.getByRole('button', { name: 'Next' })).toBeFocused();

  await page.getByRole('button', { name: 'Due' }).click();
  await expect(page).not.toHaveURL(/page=/);
  await expect(summaries(page).first()).toHaveText('Beta tiles');
  await page.getByRole('button', { name: 'Due' }).click();
  await expect(header(page, 'Due')).toHaveAttribute('aria-sort', 'descending');
  await expect(summaries(page).first()).toHaveText('Alpha paint');

  await page.getByLabel('Project', { exact: true }).selectOption(project.id);
  await expect(summaries(page)).toHaveText(['Beta tiles']);
  await page.getByRole('button', { name: 'Reset filters' }).click();

  await page.getByRole('searchbox').fill('paint');
  await page.getByRole('searchbox').press('Enter');
  await expect(summaries(page)).toHaveText(['Alpha paint']);
  await expect(page.getByText('1 task', { exact: true })).toBeVisible();
});

test('works the search, filters and headings with the keyboard alone', async ({
  page,
}) => {
  const fake = await stubModules(page);
  fake.addTask(me, { title: 'Open one' });
  fake.addTask(me, { title: 'Done one', status: 'done' });
  await page.goto('/tasks');
  await expect(summaries(page)).toHaveText(['Open one']);

  await page.getByRole('searchbox').focus();
  await page.keyboard.type('one');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/q=one/);

  for (const next of [
    page.getByRole('button', { name: 'Search', exact: true }),
    page.getByRole('button', { name: 'Clear search' }),
    page.getByLabel('Project', { exact: true }),
    page.getByLabel('Status'),
  ]) {
    await page.keyboard.press('Tab');
    await expect(next).toBeFocused();
    await expect(next).toHaveCSS('outline-style', 'solid');
  }
  // Arrow keys change a closed native select.
  await page.keyboard.press('ArrowDown');
  await expect(page).toHaveURL(/status=toDo/);

  await page.getByRole('button', { name: 'Key' }).focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/sort=key&direction=asc/);
  await expect(page.getByRole('button', { name: 'Key' })).toBeVisible();
});

// Either side of midnight, far enough from UTC that the UTC date is a different one.
const zones = [
  {
    zone: 'Pacific/Auckland',
    before: '2026-06-30T11:30:00Z',
    after: '2026-06-30T12:30:00Z',
  },
  {
    zone: 'America/Los_Angeles',
    before: '2026-07-01T06:30:00Z',
    after: '2026-07-01T07:30:00Z',
  },
];

for (const { zone, before, after } of zones) {
  test.describe(`in ${zone}`, () => {
    test.use({ timezoneId: zone });

    test('works from the local date, without shifting due dates', async ({
      page,
    }) => {
      const fake = await stubModules(page);
      const project = fake.addProject(me, { name: 'Trip' });
      fake.addTask(me, {
        title: 'June',
        dueDate: '2026-06-30',
        projectId: project.id,
      });
      const todays: (string | null)[] = [];
      page.on('request', (request) => {
        const url = new URL(request.url());
        if (url.pathname === `/api/v1/projects/${project.id}`) {
          todays.push(url.searchParams.get('today'));
        }
      });
      const figures = page.getByRole('list', { name: 'Key figures' });

      await page.clock.setFixedTime(new Date(before));
      await page.goto(`/projects/${project.id}`);
      await expect(figures).toContainText('Overdue0');
      await expect(
        page.locator('time[datetime="2026-06-30"]').first(),
      ).toContainText('30');

      // Past local midnight, the next read names the new day.
      await page.clock.setFixedTime(new Date(after));
      await page.reload();
      await expect(figures).toContainText('Overdue1');

      expect(todays).toEqual(['2026-06-30', '2026-07-01']);
    });
  });
}
