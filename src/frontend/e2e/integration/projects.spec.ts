import { expect, test } from '@playwright/test';
import { create, heading, newProject, projectList, send } from './modules';
import { register, uniqueEmail } from './support';

// These tests use the real API and a real database. Nothing is stubbed.

test('projects are created, edited, archived, restored and deleted, and persist', async ({
  page,
}) => {
  await register(page, uniqueEmail('projects'));
  await newProject(page, 'Website redesign');
  await newProject(page, 'Allotment');

  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit project' });
  await dialog.getByLabel('Description').fill('Spring planting');
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Project saved.')).toBeVisible();

  await page.getByRole('button', { name: 'Archive' }).click();
  await expect(page.getByText('Project archived.')).toBeVisible();
  await page.goto('/projects');
  await expect(projectList(page).getByRole('link')).toHaveText([
    'Website redesign',
  ]);
  await page.getByLabel('Status').selectOption('archived');
  await expect(projectList(page).getByRole('link')).toHaveText(['Allotment']);
  await expect(projectList(page)).toContainText('Spring planting');

  await projectList(page).getByRole('link', { name: 'Allotment' }).click();
  await page.getByRole('button', { name: 'Unarchive' }).click();
  await expect(page.getByText('Project unarchived.')).toBeVisible();
  await page.reload();
  await expect(heading(page, 'Allotment')).toBeVisible();
  await expect(page.getByText('Spring planting')).toBeVisible();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await page.getByRole('button', { name: 'Delete project' }).click();
  await expect(page.getByText('Project deleted.')).toBeVisible();
  await page.reload();
  await expect(projectList(page).getByRole('link')).toHaveText([
    'Website redesign',
  ]);
  // The message was for the arrival only.
  await expect(page.getByText('Project deleted.')).toBeHidden();
});

test('two users never see each other’s projects', async ({ page, browser }) => {
  await register(page, uniqueEmail('owner'));
  const secret = await create(page, 'projects', { name: 'Owner’s secret' });
  const other = await (await browser.newContext()).newPage();
  await register(other, uniqueEmail('other'));

  await other.goto('/projects');
  await expect(other.getByText('You have no projects yet')).toBeVisible();
  await other.goto(`/projects/${secret.id}`);
  await expect(heading(other, 'Project not found')).toBeVisible();
  await expect(other.getByText('Owner’s secret')).toBeHidden();
  for (const [method, suffix] of [
    ['PUT', ''],
    ['DELETE', ''],
    ['POST', '/archive'],
  ] as const) {
    const response = await send(
      other,
      method,
      `/api/v1/projects/${secret.id}${suffix}`,
      { name: 'Taken', version: secret.version },
    );
    expect(response.status(), `${method} ${suffix}`).toBe(404);
  }

  await page.goto(`/projects/${secret.id}`);
  await expect(heading(page, 'Owner’s secret')).toBeVisible();
  await expect(page.getByText('Active', { exact: true })).toBeVisible();
});

test('an edit made in another tab is not overwritten', async ({
  page,
  context,
}) => {
  await register(page, uniqueEmail('conflict'));
  const project = await create(page, 'projects', { name: 'Original' });
  await page.goto(`/projects/${project.id}`);
  await page.getByRole('button', { name: 'Edit' }).click();
  const dialog = page.getByRole('dialog', { name: 'Edit project' });
  await dialog.getByLabel('Name').fill('From the first tab');

  const second = await context.newPage();
  await second.goto(`/projects/${project.id}`);
  await second.getByRole('button', { name: 'Edit' }).click();
  await second.getByLabel('Name').fill('From the second tab');
  await second.getByRole('button', { name: 'Save changes' }).click();
  await expect(heading(second, 'From the second tab')).toBeVisible();

  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(dialog.getByRole('alert')).toContainText(
    'This project was changed elsewhere.',
  );
  await expect(dialog.getByLabel('Name')).toHaveValue('From the first tab');
  await dialog.getByRole('button', { name: 'Load the latest version' }).click();
  await expect(dialog.getByLabel('Name')).toHaveValue('From the second tab');
  await dialog.getByLabel('Name').fill('Agreed');
  await dialog.getByRole('button', { name: 'Save changes' }).click();
  await expect(heading(page, 'Agreed')).toBeVisible();
});

test('a long list is paged, and project responses are not cached', async ({
  page,
}) => {
  await register(page, uniqueEmail('paging'));
  for (let i = 0; i < 53; i += 1) {
    await create(page, 'projects', {
      name: `Project ${String(i).padStart(2, '0')}`,
    });
  }
  const response = page.waitForResponse((candidate) =>
    candidate.url().includes('/api/v1/projects?'),
  );
  await page.goto('/projects');
  expect((await response).headers()['cache-control']).toBe('no-store');

  await expect(page.getByText('53 projects')).toBeVisible();
  await expect(projectList(page).getByRole('listitem')).toHaveCount(50);
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(projectList(page).getByRole('link')).toHaveText([
    'Project 50',
    'Project 51',
    'Project 52',
  ]);
  await page.reload();
  await expect(projectList(page).getByRole('listitem')).toHaveCount(3);
});
