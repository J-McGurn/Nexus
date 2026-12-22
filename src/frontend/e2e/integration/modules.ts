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
  key: string;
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
export const taskTable = (page: Page) =>
  page.getByRole('table', { name: 'Tasks' });
export const summaries = (page: Page) =>
  taskTable(page).locator('td.column-wide a');
export const heading = (page: Page, name: string) =>
  page.getByRole('heading', { level: 1, name });
export const column = (page: Page, name: string) =>
  page.getByRole('region', { name });
export const moves = (page: Page, key: string) =>
  page.getByRole('group', { name: `Moves for ${key}` });
export const figures = (page: Page) =>
  page.getByRole('list', { name: 'Key figures' });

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
}

/** A date on this device, some days from today, as the browser would write it. */
export function day(offset: number): string {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}
