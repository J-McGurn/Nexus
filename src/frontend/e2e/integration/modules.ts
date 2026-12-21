import { expect, type Page } from '@playwright/test';

/** Sends an unsafe request with the page's own session and a fresh antiforgery token. */
export async function send(
  page: Page,
  method: 'POST' | 'PUT' | 'DELETE',
  path: string,
  data: object = {},
) {
  const token = (await (
    await page.request.get('/api/v1/auth/antiforgery')
  ).json()) as { token: string };
  return page.request.fetch(path, {
    method,
    data,
    headers: { 'X-XSRF-TOKEN': token.token },
  });
}

export interface Created {
  id: string;
  version: string;
}

/** Creates a record through the API, for data that a journey needs but is not about. */
export async function create(
  page: Page,
  module: 'projects' | 'tasks',
  data: object,
): Promise<Created> {
  const response = await send(page, 'POST', `/api/v1/${module}`, data);
  expect(response.status()).toBe(201);
  return (await response.json()) as Created;
}

export const projectList = (page: Page) =>
  page.getByRole('list', { name: 'Projects' });
export const taskList = (page: Page) =>
  page.getByRole('list', { name: 'Tasks' });
export const taskTitles = (page: Page) =>
  taskList(page).locator('.record-title');
export const checkbox = (page: Page, title: string) =>
  page.getByRole('checkbox', { name: `Mark ${title} as completed` });
export const heading = (page: Page, name: string) =>
  page.getByRole('heading', { level: 1, name });

export async function newProject(page: Page, name: string) {
  await page.goto('/projects');
  await page.getByRole('button', { name: 'New project' }).first().click();
  const dialog = page.getByRole('dialog', { name: 'New project' });
  await dialog.getByLabel('Name').fill(name);
  await dialog.getByRole('button', { name: 'Create project' }).click();
  await expect(heading(page, name)).toBeVisible();
}

export async function addTask(page: Page, title: string) {
  await page.getByRole('button', { name: 'Add task' }).click();
  const dialog = page.getByRole('dialog', { name: 'New task' });
  await dialog.getByLabel('Title').fill(title);
  await dialog.getByRole('button', { name: 'Create task' }).click();
  await expect(dialog).toBeHidden();
  await expect(taskList(page).getByRole('link', { name: title })).toBeVisible();
}
