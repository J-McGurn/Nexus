import { expect, test, type Page } from '@playwright/test';
import { FakeModules } from '../src/test/fakeModules';
import {
  accessibilityViolations,
  focusedName,
  saveAppearance,
  scrollsSideways,
  stubbedUser,
  stubModules,
  stubNotes,
  type Accent,
  type Theme,
} from './support';

const me = stubbedUser.id;
const projects = (page: Page) => page.getByRole('list', { name: 'Projects' });
const heading = (page: Page, name: string) =>
  page.getByRole('heading', { level: 1, name });
const column = (page: Page, name: string) => page.getByRole('region', { name });

async function expectNoViolations(page: Page) {
  expect(await accessibilityViolations(page)).toEqual([]);
}

test('shows the empty state and creates a project with the keyboard only', async ({
  page,
}) => {
  await stubModules(page);
  await page.goto('/projects');
  await expect(page.getByText('You have no projects yet')).toBeVisible();

  await page.getByRole('button', { name: 'New project' }).first().focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'New project' });
  await page.keyboard.press('Tab');
  await expect(dialog.getByLabel('Name')).toBeFocused();
  await page.keyboard.type('Garden');
  await page.keyboard.press('Tab');
  // Leaving the name suggests a prefix.
  await expect(dialog.getByLabel('Key prefix')).toHaveValue('GAR');
  await page.keyboard.type('Raised beds');
  await dialog.getByRole('button', { name: 'Create project' }).focus();
  await page.keyboard.press('Enter');

  await expect(heading(page, 'Garden')).toBeVisible();
  await expect(page.getByText('Project created.')).toBeVisible();
  await expect(page.getByRole('main')).toBeFocused();
});

test('edits, archives, unarchives and deletes a project', async ({ page }) => {
  const fake = await stubModules(page);
  fake.addProject(me, { name: 'Kitchen' });
  await page.goto('/projects');
  await projects(page).getByRole('link', { name: 'Kitchen' }).click();

  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit project' });
  await dialog.getByLabel('Name').fill('New kitchen');
  await dialog.getByLabel('Target date').fill('2030-06-30');
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(heading(page, 'New kitchen')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Edit' })).toBeFocused();

  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await page.getByRole('button', { name: 'Unarchive' }).click();
  await expect(page.getByText('Project unarchived.')).toBeVisible();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  const confirm = page.getByRole('dialog', { name: 'Delete this project?' });
  await expect(confirm.getByText('It has no tasks.')).toBeVisible();
  await expect(confirm.getByRole('button', { name: 'Cancel' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(confirm).toBeHidden();
  expect(await focusedName(page)).toBe('Delete');

  await page.keyboard.press('Enter');
  await confirm.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();
  await expect(page).toHaveURL(/\/projects$/);
});

test('works through the tabs, moving cards by button and by dragging', async ({
  page,
}) => {
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Website' });
  fake.addTask(me, {
    title: 'Map URLs',
    projectId: project.id,
    dueDate: '2020-01-01',
    priority: 1,
  });
  await page.goto(`/projects/${project.id}`);
  const figures = page.getByRole('list', { name: 'Key figures' });
  await expect(figures).toContainText('Overdue1');
  await expect(
    page.getByRole('table', { name: 'Needs attention' }),
  ).toContainText('WEB-1');

  await page.getByRole('tab', { name: 'Board' }).click();
  await expect(page).toHaveURL(/tab=board$/);
  const card = page.locator('[data-task]');
  // Picked up by the card itself, not by one of its buttons or its link. In several steps, as a hand moves, with a
  // window tall enough that both ends are in view.
  await page.setViewportSize({ width: 1440, height: 1000 });
  const drag = async (to: string) => {
    const from = (await card.locator('.priority').boundingBox())!;
    const target = (await column(page, to).boundingBox())!;
    await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(
      target.x + target.width / 2,
      target.y + target.height / 2,
      { steps: 10 },
    );
    await page.mouse.up();
  };
  await drag('Done');
  await expect(
    page.getByText('WEB-1 cannot be moved from To do to Done.'),
  ).toBeVisible();
  await expect(column(page, 'To do')).toContainText('Map URLs');

  await drag('In progress');
  await expect(column(page, 'In progress')).toContainText('Map URLs');
  await column(page, 'In progress')
    .getByRole('button', { name: 'Next: Done' })
    .click();
  await expect(column(page, 'Done')).toContainText('Map URLs');
  await expect(
    page.getByRole('group', { name: 'Moves for WEB-1' }),
  ).toBeFocused();
  await expect(figures).toContainText('Progress100%');

  await page.getByRole('tab', { name: /Tasks/ }).click();
  await expect(page.getByText('This project has no open tasks')).toBeVisible();
  await page.getByRole('tab', { name: 'Timeline' }).click();
  await expect(page.getByRole('list', { name: 'Timeline' })).toContainText(
    'Done, from',
  );
  await page.reload();
  await expect(page.getByRole('list', { name: 'Timeline' })).toBeVisible();
});

const appearances: { theme: Theme; accent: Accent }[] = [
  { theme: 'light', accent: 'blue' },
  { theme: 'dark', accent: 'blue' },
  { theme: 'light', accent: 'rose' },
  { theme: 'dark', accent: 'violet' },
];

for (const appearance of appearances) {
  test(`has no accessibility violations in ${appearance.theme} with the ${appearance.accent} accent`, async ({
    page,
  }) => {
    const fake = new FakeModules();
    const notes = await stubNotes(page, fake);
    await saveAppearance(page, appearance);
    await page.goto('/projects');
    await expect(page.getByText('You have no projects yet')).toBeVisible();
    await expect(page.locator('html')).toHaveAttribute(
      'data-theme',
      appearance.theme,
    );
    await expect(page.locator('html')).toHaveAttribute(
      'data-accent',
      appearance.accent,
    );

    const project = fake.addProject(me, {
      name: 'Kitchen',
      description: 'Tiles',
      targetDate: '2030-01-01',
    });
    const inProject = { projectId: project.id };
    fake.addTask(me, { title: 'Done', status: 'done', ...inProject });
    fake.addTask(me, {
      title: 'Late',
      dueDate: '2020-01-01',
      priority: 2,
      ...inProject,
    });
    fake.addTask(me, {
      title: 'Stuck',
      status: 'blocked',
      statusReason: 'Parts',
      statusBeforeBlock: 'toDo',
      ...inProject,
    });
    fake.addTask(me, { title: 'Whenever', ...inProject });
    notes.addNote(me, { title: 'Measurements', ...inProject });
    await page.goto('/projects?status=all');
    await expect(projects(page)).toBeVisible();
    await expectNoViolations(page);

    await page.goto(`/projects/${project.id}`);
    await expect(
      page.getByRole('table', { name: 'Needs attention' }),
    ).toBeVisible();
    await expect(page.getByText('Created KIT-4')).toBeVisible();
    await expectNoViolations(page);
    for (const [tab, ready] of [
      ['board', page.getByRole('region', { name: 'Blocked' })],
      ['tasks', page.getByRole('table', { name: 'Tasks' })],
      ['notes', page.getByRole('table', { name: 'Notes' })],
      ['timeline', page.getByRole('list', { name: 'Timeline' })],
    ] as const) {
      await page.goto(`/projects/${project.id}?tab=${tab}`);
      await expect(ready).toBeVisible();
      await expectNoViolations(page);
    }

    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await expect(page.getByText('Its 4 tasks will be kept')).toBeVisible();
    await expectNoViolations(page);
  });
}

test('fits a 375px screen on every tab, wrapping long names', async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 812 });
  const fake = new FakeModules();
  const notes = await stubNotes(page, fake);
  const long = 'Unbroken'.repeat(15);
  const project = fake.addProject(me, {
    name: long,
    description: 'word '.repeat(100),
  });
  fake.addTask(me, {
    title: long,
    projectId: project.id,
    dueDate: '2030-01-01',
  });

  notes.addNote(me, { title: long, projectId: project.id });

  await page.goto('/projects');
  await expect(projects(page)).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);

  for (const tab of ['overview', 'board', 'tasks', 'notes', 'timeline']) {
    await page.goto(`/projects/${project.id}?tab=${tab}`);
    await expect(page.getByRole('tabpanel')).toContainText(
      tab === 'overview' ? 'Created UNB-1' : 'Unbroken',
    );
    expect(await scrollsSideways(page), tab).toBe(false);
  }
});
