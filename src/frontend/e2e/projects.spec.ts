import { expect, test, type Page } from '@playwright/test';
import {
  accessibilityViolations,
  focusedName,
  saveAppearance,
  scrollsSideways,
  stubbedUser,
  stubModules,
  type Accent,
  type Theme,
} from './support';

const me = stubbedUser.id;
const projects = (page: Page) => page.getByRole('list', { name: 'Projects' });
const heading = (page: Page, name: string) =>
  page.getByRole('heading', { level: 1, name });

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
  await expect(dialog).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(dialog.getByLabel('Name')).toBeFocused();
  await page.keyboard.type('Garden');
  await page.keyboard.press('Tab');
  await page.keyboard.type('Raised beds');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  await expect(
    dialog.getByRole('button', { name: 'Create project' }),
  ).toBeFocused();
  await page.keyboard.press('Enter');

  await expect(heading(page, 'Garden')).toBeVisible();
  await expect(page.getByText('Project created.')).toBeVisible();
  await expect(page.getByRole('main')).toBeFocused();
  await expect(page).toHaveTitle('Garden · NEXUS');
});

test('edits, archives, unarchives and deletes a project', async ({ page }) => {
  const fake = await stubModules(page);
  fake.addProject(me, { name: 'Kitchen' });
  await page.goto('/projects');
  await projects(page).getByRole('link', { name: 'Kitchen' }).click();

  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit project' });
  await dialog.getByLabel('Name').fill('New kitchen');
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(heading(page, 'New kitchen')).toBeVisible();
  // The browser returns focus to the control that opened the dialog.
  await expect(page.getByRole('button', { name: 'Edit' })).toBeFocused();

  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await page.getByRole('button', { name: 'Unarchive' }).click();
  await expect(page.getByText('Project unarchived.')).toBeVisible();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  const confirm = page.getByRole('dialog', { name: 'Delete this project?' });
  await expect(confirm.getByText('It has no tasks.')).toBeVisible();
  await expect(confirm.getByRole('button', { name: 'Cancel' })).toBeFocused();
  // Enter on the focused Cancel button closes without deleting.
  await page.keyboard.press('Enter');
  await expect(confirm).toBeHidden();
  expect(await focusedName(page)).toBe('Delete');

  await page.keyboard.press('Enter');
  await confirm.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();
  await expect(page).toHaveURL(/\/projects$/);
  await expect(page.getByText('You have no projects yet')).toBeVisible();
});

test('keeps the filters in the address across a reload and the back button', async ({
  page,
}) => {
  const fake = await stubModules(page);
  fake.addProject(me, { name: 'Current' });
  fake.addProject(me, { name: 'Past', status: 'archived' });
  await page.goto('/projects');

  await page.getByLabel('Status').selectOption('archived');
  await page.getByLabel('Sort by').selectOption('updated');
  await expect(page).toHaveURL(/status=archived&sort=updated$/);
  await expect(projects(page).getByRole('link')).toHaveText(['Past']);

  await page.reload();
  await expect(page.getByLabel('Status')).toHaveValue('archived');
  await expect(page.getByLabel('Sort by')).toHaveValue('updated');
  await expect(projects(page).getByRole('link')).toHaveText(['Past']);

  await page.goBack();
  await expect(page).toHaveURL(/status=archived$/);
  await expect(page.getByLabel('Sort by')).toHaveValue('name');
});

const appearances: { theme: Theme; accent: Accent }[] = [
  { theme: 'light', accent: 'blue' },
  { theme: 'dark', accent: 'blue' },
  { theme: 'light', accent: 'rose' },
  { theme: 'dark', accent: 'rose' },
];

for (const appearance of appearances) {
  test(`has no accessibility violations in ${appearance.theme} with the ${appearance.accent} accent`, async ({
    page,
  }) => {
    const fake = await stubModules(page);
    await saveAppearance(page, appearance);
    // The stubbed account has no saved preferences, so the device appearance is adopted.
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
    await expectNoViolations(page);

    const project = fake.addProject(me, {
      name: 'Kitchen',
      description: 'Tiles',
    });
    fake.addTask(me, {
      title: 'Done',
      projectId: project.id,
      status: 'completed',
    });
    fake.addTask(me, {
      title: 'Open',
      projectId: project.id,
      dueDate: '2020-01-01',
      priority: 'high',
    });
    fake.addProject(me, { name: 'Old', status: 'archived' });
    await page.goto('/projects?status=all');
    await expect(projects(page)).toBeVisible();
    await expectNoViolations(page);

    await page.getByRole('button', { name: 'New project' }).click();
    await page.getByRole('button', { name: 'Create project' }).click();
    await expect(page.getByText('Enter a name.')).toBeVisible();
    await expectNoViolations(page);
    await page.keyboard.press('Escape');

    await page.goto(`/projects/${project.id}`);
    await expect(page.getByRole('list', { name: 'Tasks' })).toBeVisible();
    await expectNoViolations(page);

    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await expect(page.getByText('Its 2 tasks will be kept')).toBeVisible();
    await expectNoViolations(page);
  });
}

test('fits a 375px screen, wrapping long names', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 });
  const fake = await stubModules(page);
  const long = 'Unbroken'.repeat(15);
  const project = fake.addProject(me, {
    name: long,
    description: 'word '.repeat(100),
  });
  fake.addTask(me, { title: long, projectId: project.id });
  for (let i = 0; i < 55; i += 1) fake.addProject(me, { name: `P${i}` });

  await page.goto('/projects?sort=created&direction=asc');
  await expect(projects(page)).toBeVisible();
  await expect(
    page.getByRole('navigation', { name: 'Pagination' }),
  ).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);

  await page.getByRole('button', { name: 'New project' }).click();
  const dialog = page.getByRole('dialog', { name: 'New project' });
  const box = (await dialog.boundingBox())!;
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x + box.width).toBeLessThanOrEqual(375);
  await page.keyboard.press('Escape');

  await page.goto(`/projects/${project.id}`);
  await expect(page.getByRole('list', { name: 'Tasks' })).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);
});
