import { expect, test } from '@playwright/test';
import {
  addTask,
  column,
  create,
  figures,
  heading,
  moves,
  newProject,
  send,
  summaries,
  taskTable,
} from './modules';
import { register, uniqueEmail } from './support';

// These tests use the real API and a real database. Nothing is stubbed.

test('tasks are numbered, moved and kept through archiving and deleting their project', async ({
  page,
}) => {
  await register(page, uniqueEmail('tasks'));
  await newProject(page, 'Garage');
  await newProject(page, 'Kitchen');
  await addTask(page, 'Measure the wall');
  await addTask(page, 'Order tiles');
  await expect(figures(page)).toContainText('0 of 2 tasks done');

  await page.getByRole('tab', { name: 'Board' }).click();
  await moves(page, 'KIT-1')
    .getByRole('button', { name: 'Next: In progress' })
    .click();
  await moves(page, 'KIT-1')
    .getByRole('button', { name: 'Next: Done' })
    .click();
  await expect(column(page, 'Done')).toContainText('Measure the wall');
  await expect(figures(page)).toContainText('1 of 2 tasks done');

  // Move a task to the other project. It keeps its key.
  await page.goto('/tasks');
  await taskTable(page).getByRole('link', { name: 'Order tiles' }).click();
  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit task' });
  await dialog.getByLabel('Project').selectOption({ label: 'Garage' });
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Task saved.')).toBeVisible();
  await expect(
    page.getByRole('navigation', { name: 'Breadcrumb' }).getByText('KIT-2'),
  ).toBeVisible();
  await page.getByRole('tab', { name: 'Activity' }).click();
  await expect(page.getByRole('list', { name: 'Activity' })).toContainText(
    'Kitchen',
  );

  // An archived project's tasks stay manageable.
  await page.getByRole('link', { name: 'Garage' }).first().click();
  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await addTask(page, 'Sweep');
  await expect(page.getByText('GAR-1 added.')).toBeVisible();

  // Deleting a project keeps its tasks.
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await expect(page.getByText('Its 2 tasks will be kept')).toBeVisible();
  await page.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();

  await page.goto('/tasks?status=all&sort=title&direction=asc');
  await expect(summaries(page)).toHaveText([
    'Measure the wall',
    'Order tiles',
    'Sweep',
  ]);
  await page.getByLabel('Project', { exact: true }).selectOption('none');
  await expect(summaries(page)).toHaveText(['Order tiles', 'Sweep']);
  await page.reload();
  await expect(taskTable(page)).toContainText('GAR-1');
});

test('a user cannot see another’s tasks, comments or history', async ({
  page,
  browser,
}) => {
  await register(page, uniqueEmail('owner'));
  const project = await create(page, 'projects', { name: 'Owner’s project' });
  const task = await create(page, 'tasks', {
    title: 'Owner’s task',
    projectId: project.id,
  });
  const comment = await send(
    page,
    'POST',
    `/api/v1/tasks/${task.id}/comments`,
    { text: 'private' },
  );
  expect(comment.status()).toBe(201);
  const other = await (await browser.newContext()).newPage();
  await register(other, uniqueEmail('other'));

  await other.goto('/tasks?status=all');
  await expect(other.getByText('No tasks match these filters')).toBeVisible();
  await other.goto(`/tasks/${task.id}`);
  await expect(heading(other, 'Task not found')).toBeVisible();
  for (const path of ['', '/history', '/feed', '/comments']) {
    const response = await other.request.get(`/api/v1/tasks/${task.id}${path}`);
    expect(response.status(), path).toBe(404);
  }

  const linked = await send(other, 'POST', '/api/v1/tasks', {
    title: 'Sneaky',
    projectId: project.id,
  });
  expect(linked.status()).toBe(400);
  const moved = await send(other, 'POST', `/api/v1/tasks/${task.id}/moves`, {
    move: 'start',
  });
  expect(moved.status()).toBe(404);

  await page.goto(`/projects/${project.id}`);
  await expect(figures(page)).toContainText('0 of 1 task done');
});

test('a task edited in another tab is not overwritten', async ({
  page,
  context,
}) => {
  await register(page, uniqueEmail('conflict'));
  const task = await create(page, 'tasks', { title: 'Original' });
  await page.goto(`/tasks/${task.id}`);
  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit task' });
  await dialog.getByLabel('Title').fill('Mine');

  const second = await context.newPage();
  await second.goto(`/tasks/${task.id}`);
  await moves(second, 'TASK-1')
    .getByRole('button', { name: 'Next: In progress' })
    .click();
  await expect(second.getByText('TASK-1 moved to In progress.')).toBeVisible();

  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(dialog.getByRole('alert')).toContainText(
    'This task was changed elsewhere.',
  );
  await dialog.getByRole('button', { name: 'Load the latest version' }).click();
  await expect(dialog.getByLabel('Title')).toHaveValue('Original');
});
