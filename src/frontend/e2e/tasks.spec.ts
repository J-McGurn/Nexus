import { expect, test, type Page } from '@playwright/test';
import {
  accessibilityViolations,
  saveAppearance,
  scrollsSideways,
  stubbedUser,
  stubModules,
  type Theme,
} from './support';

const me = stubbedUser.id;
const tasks = (page: Page) => page.getByRole('list', { name: 'Tasks' });
const box = (page: Page, title: string) =>
  page.getByRole('checkbox', { name: `Mark ${title} as completed` });

async function expectNoViolations(page: Page) {
  expect(await accessibilityViolations(page)).toEqual([]);
}

test('creates a task, completes it with the keyboard and deletes it', async ({
  page,
}) => {
  const fake = await stubModules(page);
  fake.addProject(me, { name: 'Kitchen' });
  await page.goto('/tasks');
  await expect(page.getByText('You have no tasks yet')).toBeVisible();

  await page.getByRole('button', { name: 'New task' }).first().click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  await dialog.getByLabel('Title').fill('Order tiles');
  await dialog.getByLabel('Project').selectOption({ label: 'Kitchen' });
  await dialog.getByLabel('Priority').selectOption('high');
  await dialog.getByLabel('Due date').fill('2030-05-04');
  await dialog.getByRole('button', { name: 'Create task' }).click();

  await expect(page.getByText('Task created.')).toBeVisible();
  await expect(tasks(page)).toContainText('High priority');
  // Reached with the keyboard, so that the focus ring is shown.
  await box(page, 'Order tiles').focus();
  await page.keyboard.press('Shift+Tab');
  await page.keyboard.press('Tab');
  await expect(box(page, 'Order tiles')).toBeFocused();
  const outline = await page.evaluate(
    () => getComputedStyle(document.activeElement!).outlineStyle,
  );
  expect(outline).toBe('solid');
  await page.keyboard.press('Space');
  await expect(page.getByText('Task completed.')).toBeVisible();
  await expect(page.getByText('You have no open tasks')).toBeVisible();

  await page.getByLabel('Status').selectOption('completed');
  await expect(box(page, 'Order tiles')).toBeChecked();
  await tasks(page).getByRole('link', { name: 'Order tiles' }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Order tiles' }),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Reopen' }).click();
  await expect(page.getByText('Task reopened.')).toBeVisible();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await page.getByRole('button', { name: 'Delete task' }).click();
  await expect(page.getByText('Task deleted.')).toBeVisible();
  await expect(page).toHaveURL(/\/tasks$/);
});

test('follows a task to its project and works in that project’s task section', async ({
  page,
}) => {
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Kitchen' });
  fake.addTask(me, { title: 'Measure', projectId: project.id });
  await page.goto('/tasks');

  await tasks(page).getByRole('link', { name: 'Kitchen' }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Kitchen' }),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Add task' }).click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  await expect(dialog.getByLabel('Project')).toHaveValue(project.id);
  await dialog.getByLabel('Title').fill('Paint');
  await dialog.getByRole('button', { name: 'Create task' }).click();
  await expect(page.getByText('0 of 2 tasks completed (0%)')).toBeVisible();

  await box(page, 'Measure').check();
  await expect(page.getByText('1 of 2 tasks completed (50%)')).toBeVisible();
});

for (const theme of ['light', 'dark'] satisfies Theme[]) {
  test(`has no accessibility violations in the ${theme} theme`, async ({
    page,
  }) => {
    const fake = await stubModules(page);
    await saveAppearance(page, { theme, accent: 'teal' });
    await page.goto('/tasks');
    await expect(page.getByText('You have no tasks yet')).toBeVisible();
    await expect(page.locator('html')).toHaveAttribute('data-theme', theme);
    await expect(page.locator('html')).toHaveAttribute('data-accent', 'teal');
    await expectNoViolations(page);

    const task = fake.addTask(me, {
      title: 'Late',
      dueDate: '2020-01-01',
      priority: 'low',
    });
    fake.addTask(me, { title: 'Done', status: 'completed' });
    await page.goto('/tasks?status=all');
    await expect(tasks(page)).toBeVisible();
    await expectNoViolations(page);

    await page.getByRole('button', { name: 'New task' }).click();
    await page.getByRole('button', { name: 'Create task' }).click();
    await expect(page.getByText('Enter a title.')).toBeVisible();
    await expectNoViolations(page);
    await page.keyboard.press('Escape');

    await page.goto(`/tasks/${task.id}`);
    await expect(
      page.getByRole('heading', { level: 1, name: 'Late' }),
    ).toBeVisible();
    await expectNoViolations(page);
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await expectNoViolations(page);
  });
}

test('keeps rows and the dialog usable on a 375px screen', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 700 });
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Project'.repeat(16) });
  const task = fake.addTask(me, {
    title: 'Unbroken'.repeat(24),
    projectId: project.id,
    priority: 'high',
    dueDate: '2020-01-01',
  });
  await page.goto('/tasks');
  await expect(tasks(page)).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);
  const check = (await page.getByRole('checkbox').boundingBox())!;
  expect(check.x).toBeGreaterThanOrEqual(0);

  await page.getByRole('button', { name: 'New task' }).click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  const bounds = (await dialog.boundingBox())!;
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(375);
  expect(bounds.y + bounds.height).toBeLessThanOrEqual(700);
  // The dialog scrolls to its buttons.
  await dialog
    .getByRole('button', { name: 'Create task' })
    .scrollIntoViewIfNeeded();
  await expect(
    dialog.getByRole('button', { name: 'Create task' }),
  ).toBeInViewport();
  await page.keyboard.press('Escape');

  await page.goto(`/tasks/${task.id}`);
  await expect(page.getByRole('button', { name: 'Complete' })).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);
});
