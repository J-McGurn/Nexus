import { expect, test } from '@playwright/test';
import {
  column,
  create,
  day,
  figures,
  heading,
  moves,
  send,
  summaries,
  taskTable,
} from './modules';
import { register, uniqueEmail } from './support';

// These tests use the real API and a real database. Nothing is stubbed.

test('a project is read, sorted, moved through, discussed and left again', async ({
  page,
}) => {
  await register(page, uniqueEmail('journey'));
  const project = await create(page, 'projects', { name: 'Website relaunch' });
  const inProject = { projectId: project.id };
  await create(page, 'tasks', {
    title: 'Map URLs',
    priority: 1,
    dueDate: day(-3),
    ...inProject,
  });
  await create(page, 'tasks', {
    title: 'Sign off copy',
    priority: 2,
    dueDate: day(4),
    ...inProject,
  });
  const finished = await create(page, 'tasks', {
    title: 'Pick tokens',
    dueDate: day(1),
    ...inProject,
  });
  for (const move of ['start', 'complete']) {
    await send(page, 'POST', `/api/v1/tasks/${finished.id}/moves`, { move });
  }

  // Open the project and read its figures.
  await page.goto(`/projects/${project.id}`);
  await expect(figures(page)).toContainText('1 of 3 tasks done');
  await expect(figures(page)).toContainText('Oldest 3 days late');
  await expect(figures(page)).toContainText('1 at P1 or P2');
  await expect(
    page.getByRole('table', { name: 'Needs attention' }),
  ).toContainText('WEB-1');

  // Sort the task table by due date.
  await page.getByRole('tab', { name: /Tasks/ }).click();
  await page.getByRole('button', { name: 'Due' }).click();
  await expect(summaries(page)).toHaveText(['Map URLs', 'Sign off copy']);
  await page.getByRole('button', { name: 'Due' }).click();
  await expect(summaries(page)).toHaveText(['Sign off copy', 'Map URLs']);

  // Start a task from the board, block it and unblock it.
  await page.getByRole('tab', { name: 'Board' }).click();
  await moves(page, 'WEB-2')
    .getByRole('button', { name: 'Next: In progress' })
    .click();
  await expect(column(page, 'In progress')).toContainText('Sign off copy');
  await moves(page, 'WEB-2').getByRole('button', { name: 'More' }).click();
  await moves(page, 'WEB-2').getByRole('button', { name: 'Block' }).click();
  const block = page.getByRole('dialog', { name: 'Block WEB-2' });
  await block.getByLabel('What is it waiting for?').fill('Legal review');
  await block.getByRole('button', { name: 'Block task' }).click();
  await expect(column(page, 'Blocked')).toContainText('Legal review');
  await moves(page, 'WEB-2')
    .getByRole('button', { name: 'Previous: In progress' })
    .click();
  await expect(column(page, 'In progress')).toContainText('Sign off copy');

  // Reopen a done task.
  await moves(page, 'WEB-3')
    .getByRole('button', { name: 'Previous: In progress' })
    .click();
  await expect(column(page, 'In progress')).toContainText('Pick tokens');
  await expect(figures(page)).toContainText('0 of 3 tasks done');

  // Open a task full screen, edit a comment, read its activity and view its workflow.
  await column(page, 'In progress')
    .getByRole('link', { name: /Sign off copy/ })
    .click();
  await expect(heading(page, 'Sign off copy')).toBeVisible();
  await page.getByLabel('Add a comment').fill('Sent to legal');
  await page.getByRole('button', { name: 'Add comment' }).click();
  await page.getByRole('button', { name: /^Edit comment from/ }).click();
  await page.getByLabel('Edit comment').fill('Sent to legal on Monday');
  await page.getByRole('button', { name: 'Save comment' }).click();
  await expect(page.getByText('Sent to legal on Monday')).toBeVisible();
  await expect(page.getByText(/· edited/)).toBeVisible();

  await page.getByRole('tab', { name: 'Activity' }).click();
  const activity = page.getByRole('list', { name: 'Activity' });
  await expect(activity).toContainText('Start: To do → In progress');
  await expect(activity).toContainText('Block: In progress → Blocked');
  await expect(activity).toContainText('Reason: Legal review');
  await expect(activity).toContainText('Unblock: Blocked → In progress');
  await expect(activity).not.toContainText('Sent to legal');

  await page.getByRole('button', { name: 'View workflow' }).click();
  await expect(
    page.getByRole('dialog', { name: 'Task workflow' }),
  ).toBeVisible();
  await page.keyboard.press('Escape');

  await page
    .getByRole('link', { name: 'Close and return to the task list' })
    .click();
  await expect(page).toHaveURL(
    new RegExp(`/projects/${project.id}\\?tab=board`),
  );
  await expect(column(page, 'In progress')).toContainText('Sign off copy');

  // Cancelling takes a task off the board and out of progress, and the table still finds it.
  await moves(page, 'WEB-1').getByRole('button', { name: 'More' }).click();
  await moves(page, 'WEB-1').getByRole('button', { name: 'Cancel' }).click();
  const cancel = page.getByRole('dialog', { name: 'Cancel WEB-1' });
  await cancel.getByLabel('Why will it not be done?').fill('Out of scope');
  await cancel.getByRole('button', { name: 'Cancel task' }).click();
  await expect(figures(page)).toContainText('0 of 2 tasks done');
  await expect(page.getByRole('link', { name: /Map URLs/ })).toBeHidden();
  await page.getByRole('tab', { name: /Tasks/ }).click();
  await page.getByLabel('Status').selectOption('cancelled');
  await expect(taskTable(page)).toContainText('Map URLs');
});

test('the default order is priority, due date and natural key order, across pages', async ({
  page,
}) => {
  await register(page, uniqueEmail('order'));
  const project = await create(page, 'projects', { name: 'Web' });
  for (let i = 1; i <= 52; i += 1) {
    await create(page, 'tasks', { title: `Box ${i}`, projectId: project.id });
  }
  await create(page, 'tasks', { title: 'Urgent', priority: 1 });

  await page.goto('/tasks');
  await expect(page.getByText('53 tasks')).toBeVisible();
  const keys = taskTable(page).locator('.task-key');
  await expect(keys.first()).toHaveText('TASK-1');
  await expect(keys.nth(1)).toHaveText('WEB-1');
  await expect(keys.nth(3)).toHaveText('WEB-3');
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(keys).toHaveText(['WEB-50', 'WEB-51', 'WEB-52']);
  await page.getByRole('searchbox').fill('web-5');
  await page.getByRole('searchbox').press('Enter');
  await expect(keys).toHaveText(['WEB-5', 'WEB-50', 'WEB-51', 'WEB-52']);
});
