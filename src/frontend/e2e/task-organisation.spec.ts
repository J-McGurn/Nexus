import { expect, test, type Page } from '@playwright/test';
import { stubbedUser, stubModules } from './support';

const me = stubbedUser.id;
const titles = (page: Page) =>
  page.getByRole('list', { name: 'Tasks' }).locator('.record-title');

test('filters, searches, sorts and pages the task list', async ({ page }) => {
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Kitchen' });
  fake.addTask(me, {
    title: 'Beta tiles',
    projectId: project.id,
    priority: 'low',
    dueDate: '2099-01-02',
  });
  fake.addTask(me, {
    title: 'Alpha paint',
    priority: 'high',
    dueDate: '2099-01-03',
  });
  for (let i = 0; i < 55; i += 1) {
    fake.addTask(me, { title: `Zed ${String(i).padStart(2, '0')}` });
  }
  await page.goto('/tasks');

  await expect(page.getByText('57 tasks')).toBeVisible();
  await expect(titles(page).first()).toHaveText('Beta tiles');
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(page).toHaveURL(/page=2/);
  await expect(titles(page)).toHaveCount(7);
  await expect(page.getByRole('button', { name: 'Next' })).toBeFocused();

  await page.getByLabel('Sort by').selectOption('title');
  await expect(page).not.toHaveURL(/page=/);
  await expect(titles(page).first()).toHaveText('Alpha paint');

  await page.getByLabel('Sort by').selectOption('priority');
  await expect(titles(page).first()).toHaveText('Alpha paint');

  await page.getByLabel('Priority').selectOption('low');
  await expect(titles(page)).toHaveText(['Beta tiles']);
  await page.getByRole('button', { name: 'Reset filters' }).click();

  await page.getByLabel('Project', { exact: true }).selectOption(project.id);
  await expect(titles(page)).toHaveText(['Beta tiles']);
  await page.getByRole('button', { name: 'Reset filters' }).click();

  await page.getByLabel('Due').selectOption('upcoming');
  await expect(titles(page)).toHaveText(['Beta tiles', 'Alpha paint']);

  await page.getByRole('searchbox').fill('paint');
  await page.getByRole('searchbox').press('Enter');
  await expect(titles(page)).toHaveText(['Alpha paint']);
  await expect(page.getByText('1 task', { exact: true })).toBeVisible();
});

test('works the search, filters and sorting with the keyboard alone', async ({
  page,
}) => {
  const fake = await stubModules(page);
  fake.addTask(me, { title: 'Open one', priority: 'high' });
  fake.addTask(me, { title: 'Done one', status: 'completed' });
  await page.goto('/tasks');
  await expect(titles(page)).toHaveText(['Open one']);

  await page.getByRole('searchbox').focus();
  await page.keyboard.type('one');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/q=one/);

  // Search, Clear search, then the filters in reading order, each with a visible focus ring.
  for (const next of [
    page.getByRole('button', { name: 'Search', exact: true }),
    page.getByRole('button', { name: 'Clear search' }),
    page.getByLabel('Status'),
  ]) {
    await page.keyboard.press('Tab');
    await expect(next).toBeFocused();
    await expect(next).toHaveCSS('outline-style', 'solid');
  }
  // Arrow keys change a closed native select.
  await page.keyboard.press('ArrowDown');
  await expect(page).toHaveURL(/status=completed/);
  await expect(titles(page)).toHaveText(['Done one']);

  for (const label of ['Project', 'Priority', 'Due', 'Sort by', 'Direction']) {
    await page.keyboard.press('Tab');
    await expect(page.getByLabel(label, { exact: true })).toBeFocused();
  }
  await page.keyboard.press('ArrowDown');
  await expect(page).toHaveURL(/direction=desc/);

  await page.keyboard.press('Tab');
  await expect(
    page.getByRole('button', { name: 'Reset filters' }),
  ).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/tasks$/);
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

    test('asks with the local date and shows due dates without shifting them', async ({
      page,
    }) => {
      const fake = await stubModules(page);
      fake.addTask(me, { title: 'June', dueDate: '2026-06-30' });
      fake.addTask(me, { title: 'July', dueDate: '2026-07-01' });
      const todays: (string | null)[] = [];
      page.on('request', (request) => {
        const url = new URL(request.url());
        if (url.pathname === '/api/v1/tasks' && url.searchParams.has('due')) {
          todays.push(url.searchParams.get('today'));
        }
      });

      await page.clock.setFixedTime(new Date(before));
      await page.goto('/tasks?due=today');
      await expect(titles(page)).toHaveText(['June']);
      await expect(page.getByText('Due today', { exact: true })).toHaveCount(2);
      await expect(page.locator('time[datetime="2026-06-30"]')).toContainText(
        '30',
      );

      // Past local midnight, the next request names the new day.
      await page.clock.setFixedTime(new Date(after));
      await page.getByLabel('Sort by').selectOption('title');
      await expect(titles(page)).toHaveText(['July']);

      expect(todays).toEqual(['2026-06-30', '2026-07-01']);
    });
  });
}

test('keeps the filters and progress usable on a 375px screen', async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 812 });
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Kitchen' });
  fake.addTask(me, { title: 'One', projectId: project.id });
  await page.goto('/tasks');

  for (const label of ['Status', 'Priority', 'Due', 'Sort by', 'Direction']) {
    const bounds = (await page.getByLabel(label).boundingBox())!;
    expect(bounds.x, label).toBeGreaterThanOrEqual(0);
    expect(bounds.x + bounds.width, label).toBeLessThanOrEqual(375);
  }
  expect(
    await page.evaluate(
      () =>
        document.documentElement.scrollWidth <=
        document.documentElement.clientWidth,
    ),
  ).toBe(true);

  await page.goto('/projects');
  const bar = (await page.getByRole('progressbar').boundingBox())!;
  expect(bar.width).toBeGreaterThan(100);
  expect(bar.x + bar.width).toBeLessThanOrEqual(375);
});
