import { expect, test } from '@playwright/test';
import {
  addTask,
  checkbox,
  create,
  heading,
  newProject,
  send,
  taskList,
  taskTitles,
} from './modules';
import { register, uniqueEmail } from './support';

// These tests use the real API and a real database. Nothing is stubbed.

test('tasks are completed, moved and kept through archiving and deleting their project', async ({
  page,
}) => {
  await register(page, uniqueEmail('tasks'));
  await newProject(page, 'Garage');
  await newProject(page, 'Kitchen');
  await addTask(page, 'Measure the wall');
  await addTask(page, 'Order tiles');
  await expect(page.getByText('0 of 2 tasks completed (0%)')).toBeVisible();

  await checkbox(page, 'Measure the wall').click();
  await expect(page.getByText('1 of 2 tasks completed (50%)')).toBeVisible();
  await page.getByLabel('Show').selectOption('completed');
  await checkbox(page, 'Measure the wall').click();
  await expect(page.getByText('0 of 2 tasks completed (0%)')).toBeVisible();

  // Move a task to the other project.
  await page.goto('/tasks');
  await taskList(page).getByRole('link', { name: 'Order tiles' }).click();
  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit task' });
  await dialog.getByLabel('Project').selectOption({ label: 'Garage' });
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByRole('link', { name: 'Garage' })).toBeVisible();

  // An archived project's tasks stay manageable.
  await page.getByRole('link', { name: 'Garage' }).click();
  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await addTask(page, 'Sweep');
  await checkbox(page, 'Sweep').click();
  await expect(page.getByText('1 of 2 tasks completed (50%)')).toBeVisible();

  // Deleting a project keeps its tasks.
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await expect(page.getByText('Its 2 tasks will be kept')).toBeVisible();
  await page.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();

  await page.goto('/tasks?status=all&sort=title');
  await expect(taskTitles(page)).toHaveText([
    'Measure the wall',
    'Order tiles',
    'Sweep',
  ]);
  await page.getByLabel('Project', { exact: true }).selectOption('none');
  await expect(taskTitles(page)).toHaveText(['Order tiles', 'Sweep']);
  await page.reload();
  await expect(taskTitles(page)).toHaveText(['Order tiles', 'Sweep']);
  await expect(checkbox(page, 'Sweep')).toBeChecked();
  await taskList(page).getByRole('link', { name: 'Sweep' }).click();
  await expect(page.getByText('No project')).toBeVisible();
});

test('a user cannot see another’s tasks or file a task in their project', async ({
  page,
  browser,
}) => {
  await register(page, uniqueEmail('owner'));
  const project = await create(page, 'projects', { name: 'Owner’s project' });
  const task = await create(page, 'tasks', {
    title: 'Owner’s task',
    projectId: project.id,
  });
  const other = await (await browser.newContext()).newPage();
  await register(other, uniqueEmail('other'));

  await other.goto('/tasks?status=all');
  await expect(other.getByText('No tasks match these filters')).toBeVisible();
  await other.goto(`/tasks/${task.id}`);
  await expect(heading(other, 'Task not found')).toBeVisible();

  const linked = await send(other, 'POST', '/api/v1/tasks', {
    title: 'Sneaky',
    projectId: project.id,
  });
  expect(linked.status()).toBe(400);
  expect(await linked.json()).toMatchObject({
    errors: { projectId: ['Choose one of your projects.'] },
  });
  const own = await create(other, 'tasks', { title: 'Mine' });
  const moved = await send(other, 'PUT', `/api/v1/tasks/${own.id}`, {
    title: 'Mine',
    projectId: project.id,
    version: own.version,
  });
  expect(moved.status()).toBe(400);
  const completed = await send(
    other,
    'POST',
    `/api/v1/tasks/${task.id}/complete`,
  );
  expect(completed.status()).toBe(404);

  await page.goto(`/projects/${project.id}`);
  await expect(page.getByText('0 of 1 task completed (0%)')).toBeVisible();
  await expect(taskTitles(page)).toHaveText(['Owner’s task']);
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
  await second.getByRole('button', { name: 'Complete' }).click();
  await expect(second.getByText('Task completed.')).toBeVisible();

  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(dialog.getByRole('alert')).toContainText(
    'This task was changed elsewhere.',
  );
  await dialog.getByRole('button', { name: 'Load the latest version' }).click();
  await expect(dialog.getByLabel('Title')).toHaveValue('Original');
});
