import { expect, test } from '@playwright/test';
import { checkbox, create, heading, projectList, taskTitles } from './modules';
import { register, uniqueEmail } from './support';

// These tests use the real API and a real database. Nothing is stubbed.

/** A date on this device, some days from today, as the browser would write it. */
function day(offset: number): string {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

test('priorities and due dates are filtered, searched, sorted, paged and counted as progress', async ({
  page,
  browser,
}) => {
  await register(page, uniqueEmail('organise'));
  const project = await create(page, 'projects', { name: 'Move house' });
  await create(page, 'tasks', {
    title: 'Book van',
    projectId: project.id,
    priority: 'high',
    dueDate: day(-1),
  });
  await create(page, 'tasks', {
    title: 'Pack books',
    projectId: project.id,
    priority: 'low',
    dueDate: day(0),
  });
  await create(page, 'tasks', {
    title: 'Change address',
    priority: 'medium',
    dueDate: day(5),
  });
  for (let i = 0; i < 52; i += 1) {
    await create(page, 'tasks', {
      title: `Box ${String(i).padStart(2, '0')}`,
    });
  }

  await page.goto('/tasks');
  await expect(page.getByText('55 tasks')).toBeVisible();
  await expect(taskTitles(page).first()).toHaveText('Book van');
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(taskTitles(page)).toHaveCount(5);

  await page.getByLabel('Due').selectOption('overdue');
  await expect(taskTitles(page)).toHaveText(['Book van']);
  await page.getByLabel('Due').selectOption('today');
  await expect(taskTitles(page)).toHaveText(['Pack books']);
  await page.getByLabel('Due').selectOption('upcoming');
  await expect(taskTitles(page)).toHaveText(['Change address']);
  await page.getByLabel('Due').selectOption('none');
  await expect(page.getByText('52 tasks')).toBeVisible();
  await page.getByRole('button', { name: 'Reset filters' }).click();

  await page.getByLabel('Priority').selectOption('low');
  await expect(taskTitles(page)).toHaveText(['Pack books']);
  await page.getByRole('button', { name: 'Reset filters' }).click();

  await page.getByRole('searchbox').fill('BOOK');
  await page.getByRole('searchbox').press('Enter');
  await expect(taskTitles(page)).toHaveText(['Book van', 'Pack books']);
  await page.getByLabel('Sort by').selectOption('title');
  await page.getByLabel('Direction').selectOption('desc');
  await expect(taskTitles(page)).toHaveText(['Pack books', 'Book van']);
  await page.getByLabel('Sort by').selectOption('priority');
  await expect(taskTitles(page)).toHaveText(['Book van', 'Pack books']);

  await page.getByRole('button', { name: 'Reset filters' }).click();
  await page.getByLabel('Project', { exact: true }).selectOption(project.id);
  await expect(taskTitles(page)).toHaveText(['Book van', 'Pack books']);

  await page.goto(`/projects/${project.id}`);
  await expect(page.getByText('0 of 2 tasks completed (0%)')).toBeVisible();
  await checkbox(page, 'Book van').click();
  await expect(page.getByText('1 of 2 tasks completed (50%)')).toBeVisible();
  await checkbox(page, 'Pack books').click();
  await expect(page.getByText('2 of 2 tasks completed (100%)')).toBeVisible();

  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await page.goto('/projects?status=archived');
  await expect(projectList(page)).toContainText(
    '2 of 2 tasks completed (100%)',
  );
  await page.goto('/projects?status=all&q=HOUSE');
  await expect(projectList(page).getByRole('link')).toHaveText(['Move house']);

  const other = await (await browser.newContext()).newPage();
  await register(other, uniqueEmail('nobody'));
  await other.goto('/tasks?q=book&status=all');
  await expect(other.getByText('No tasks match these filters')).toBeVisible();
  await other.goto('/projects?status=all&q=house');
  await expect(other.getByText('No projects match your search')).toBeVisible();

  await page.goto(`/projects/${project.id}`);
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await page.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();
  await page.goto('/tasks?status=completed');
  await expect(taskTitles(page)).toHaveCount(2);
  await expect(heading(page, 'Tasks')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Move house' })).toBeHidden();
});
