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
const table = (page: Page) => page.getByRole('table', { name: 'Tasks' });
const heading = (page: Page, name: string) =>
  page.getByRole('heading', { level: 1, name });
const moves = (page: Page, key: string) =>
  page.getByRole('group', { name: `Moves for ${key}` });

async function expectNoViolations(page: Page) {
  expect(await accessibilityViolations(page)).toEqual([]);
}

test('creates a task, moves it through the workflow by keyboard and deletes it', async ({
  page,
}) => {
  const fake = await stubModules(page);
  fake.addProject(me, { name: 'Website' });
  await page.goto('/tasks');
  await expect(page.getByText('You have no tasks yet')).toBeVisible();

  await page.getByRole('button', { name: 'Create task' }).click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  await dialog.getByLabel('Title').fill('Map URLs');
  await dialog.getByLabel('Project').selectOption({ label: 'Website' });
  await dialog.getByLabel('Due date').fill('2030-05-04');
  await dialog.getByRole('button', { name: 'Create task' }).click();
  await expect(page.getByText('WEB-1 created.')).toBeVisible();
  await expect(table(page)).toContainText('P3');

  await table(page).getByRole('link', { name: 'Map URLs' }).click();
  await expect(heading(page, 'Map URLs')).toBeVisible();
  await expect(page.getByRole('main')).toBeFocused();
  // The sidebar stays beside the task.
  await expect(page.getByRole('navigation', { name: 'Primary' })).toBeVisible();

  const next = moves(page, 'WEB-1').getByRole('button', {
    name: 'Next: In progress',
  });
  await next.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByText('WEB-1 moved to In progress.')).toBeVisible();

  await moves(page, 'WEB-1').getByRole('button', { name: 'More' }).focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Tab');
  await expect(
    moves(page, 'WEB-1').getByRole('button', { name: 'Block' }),
  ).toBeFocused();
  await page.keyboard.press('Enter');
  const reason = page.getByRole('dialog', { name: 'Block WEB-1' });
  await reason.getByLabel('What is it waiting for?').fill('DNS');
  await reason.getByRole('button', { name: 'Block task' }).click();
  await expect(page.getByText('Reason: DNS').first()).toBeVisible();
  await moves(page, 'WEB-1')
    .getByRole('button', { name: 'Previous: In progress' })
    .click();

  await page.getByRole('button', { name: 'View workflow' }).click();
  const workflow = page.getByRole('dialog', { name: 'Task workflow' });
  await expect(workflow.getByRole('img')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(workflow).toBeHidden();
  await expect(
    page.getByRole('button', { name: 'View workflow' }),
  ).toBeFocused();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await page.getByRole('button', { name: 'Delete task' }).click();
  await expect(page.getByText('WEB-1 deleted.')).toBeVisible();
  await expect(page).toHaveURL(/\/tasks$/);
});

test('comments on a task and reads its activity', async ({ page }) => {
  const fake = await stubModules(page);
  const task = fake.addTask(me, { title: 'Talk' });
  await page.goto(`/tasks/${task.id}`);

  await page.getByLabel('Add a comment').fill('First thought');
  await page.getByRole('button', { name: 'Add comment' }).click();
  await expect(page.getByText('Comment added.')).toBeVisible();
  await page.getByRole('button', { name: /^Edit comment from/ }).click();
  await expect(page.getByLabel('Edit comment')).toBeFocused();
  await page.getByLabel('Edit comment').fill('Second thought');
  await page.getByRole('button', { name: 'Save comment' }).click();
  await expect(page.getByText('Second thought')).toBeVisible();
  await expect(page.getByText(/· edited/)).toBeVisible();

  await page.getByRole('tab', { name: 'All' }).focus();
  await page.keyboard.press('End');
  await expect(page.getByRole('tab', { name: 'Activity' })).toBeFocused();
  await expect(page.getByRole('list', { name: 'Activity' })).toContainText(
    'Created “Talk”',
  );

  await page.getByRole('button', { name: 'Share' }).click();
  await expect(page.getByText(/Link copied\.|Copy this link:/)).toBeVisible();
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
    await expectNoViolations(page);

    const project = fake.addProject(me, { name: 'Website' });
    const task = fake.addTask(me, {
      title: 'Late',
      projectId: project.id,
      dueDate: '2020-01-01',
      priority: 1,
    });
    for (const [priority, status] of [
      [2, 'inProgress'],
      [3, 'blocked'],
      [4, 'done'],
      [5, 'cancelled'],
    ] as const) {
      fake.addTask(me, {
        title: status,
        status,
        priority,
        statusReason:
          status === 'blocked' || status === 'cancelled' ? 'why' : null,
        statusBeforeBlock: status === 'blocked' ? 'toDo' : null,
      });
    }
    fake.addComment(task, 'A note');
    await page.goto('/tasks?status=all');
    await expect(table(page)).toBeVisible();
    await expectNoViolations(page);

    await page.getByRole('button', { name: 'Create task' }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Create task' })
      .click();
    await expect(page.getByText('Enter a title.')).toBeVisible();
    await expectNoViolations(page);
    await page.keyboard.press('Escape');

    await page.goto(`/tasks/${task.id}`);
    await expect(heading(page, 'Late')).toBeVisible();
    await expect(page.getByText('A note')).toBeVisible();
    await expectNoViolations(page);
    await moves(page, 'WEB-1').getByRole('button', { name: 'More' }).click();
    await expectNoViolations(page);
    // The open menu covers what is below it, as a menu does.
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'View workflow' }).click();
    await expectNoViolations(page);
  });
}

test('fits a 375px screen', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 700 });
  const fake = await stubModules(page);
  const project = fake.addProject(me, { name: 'Project'.repeat(16) });
  const task = fake.addTask(me, {
    title: 'Unbroken'.repeat(24),
    projectId: project.id,
    priority: 1,
    dueDate: '2020-01-01',
  });
  await page.goto('/tasks');
  await expect(table(page)).toBeVisible();
  // The table scrolls inside itself, and the page does not.
  expect(await scrollsSideways(page)).toBe(false);

  await page.getByRole('button', { name: 'Create task' }).click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  const bounds = (await dialog.boundingBox())!;
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(375);
  expect(bounds.y + bounds.height).toBeLessThanOrEqual(700);
  await page.keyboard.press('Escape');

  await page.goto(`/tasks/${task.id}`);
  await expect(moves(page, task.key)).toBeVisible();
  expect(await scrollsSideways(page)).toBe(false);
});
