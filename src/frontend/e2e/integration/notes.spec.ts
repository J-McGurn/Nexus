import { readFileSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { register, signIn, signOut, uniqueEmail } from './support';
import { create, send } from './modules';

/* Notes with nothing stubbed: the real API, the production build of the frontend and a real database. */

const row = (page: Page, name: string | RegExp) =>
  page.getByRole('treeitem', { name, exact: typeof name === 'string' });
const pane = (page: Page) => page.locator('.note-pane:not([hidden])');
const editor = (page: Page) => pane(page).locator('.note-content');
const title = (page: Page) =>
  pane(page).getByRole('textbox', { name: 'Note title' });
const status = (page: Page) => pane(page).getByTestId('save-status');
const saved = (page: Page) => expect(status(page)).toHaveText(/^Saved /);
const tool = (page: Page, name: string) =>
  pane(page).getByRole('toolbar').getByRole('button', { name, exact: true });
const tabs = (page: Page) =>
  page.getByRole('navigation', { name: 'Open notes' });

// A real 40 by 20 PNG.
const png = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJklEQVR4nO3NMQ0AAAgDsPk3DRb4SPqqkWp6mkIgEAgEAoFA8E8sMSXcBmxxkQQAAAAASUVORK5CYII=',
  'base64',
);

async function newFolder(page: Page, name: string, inside?: string) {
  if (inside) await row(page, `Folder ${inside}`).focus();
  await page.getByRole('button', { name: 'New note or folder' }).click();
  await page.getByRole('menuitem', { name: 'New folder' }).click();
  await page.getByRole('textbox', { name: 'Folder name' }).fill(name);
  await page.keyboard.press('Enter');
  await expect(row(page, `Folder ${name}`)).toBeVisible();
}

async function newNote(page: Page, name: string) {
  await page.getByRole('button', { name: 'New note or folder' }).click();
  await page.getByRole('menuitem', { name: 'New note' }).click();
  await expect(title(page)).toBeFocused();
  await page.keyboard.type(name);
  await page.keyboard.press('Enter');
  await saved(page);
}

test('folders, notes and formatting are kept, and a folder is deleted with everything in it', async ({
  page,
}) => {
  await register(page, uniqueEmail('notes'));
  await page.goto('/notes');
  await expect(page.getByText('No notes yet')).toBeVisible();

  await newFolder(page, 'Work');
  await newFolder(page, 'Website', 'Work');
  await row(page, 'Folder Website').focus();
  await newNote(page, 'Retro');

  await page.keyboard.type('The pipeline ran.');
  await page.keyboard.press('Enter');
  await tool(page, 'H2 (heading 2)').click();
  await page.keyboard.type('Actions');
  await page.keyboard.press('Enter');
  await tool(page, 'Checklist').click();
  await page.keyboard.type('Book sessions');
  await editor(page).getByRole('checkbox').check();
  await page.keyboard.press('Control+End');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Enter');
  await tool(page, 'Insert table').click();
  await page.keyboard.type('Area');
  // Below the table there is room to go on.
  await page.keyboard.press('Control+End');
  await tool(page, 'Link').click();
  const link = page.getByRole('dialog', { name: 'Add link' });
  await link.getByLabel('Link address').fill('javascript:alert(1)');
  await link.getByRole('button', { name: 'Save link' }).click();
  await expect(link.getByText(/starts with https/)).toBeVisible();
  await link.getByLabel('Link address').fill('https://example.com/board');
  await link.getByRole('button', { name: 'Save link' }).click();
  // The closing dialog gives focus back to its button, after which the text can take it.
  await expect(link).toBeHidden();
  await editor(page).getByText('The pipeline ran.').click({ clickCount: 3 });
  await tool(page, 'Increase font size').click();
  await saved(page);

  await page.reload();
  await expect(editor(page).locator('[data-font-size="18"]')).toHaveText(
    'The pipeline ran.',
  );
  await expect(row(page, 'Note Retro')).toHaveAttribute('aria-level', '3');
  await expect(editor(page).locator('h2')).toHaveText('Actions');
  await expect(editor(page).getByRole('checkbox')).toBeChecked();
  await expect(editor(page).locator('th').first()).toHaveText('Area');
  await expect(
    editor(page).getByRole('link', { name: 'https://example.com/board' }),
  ).toHaveAttribute('rel', 'noopener noreferrer nofollow');

  // Search reaches into the nested note, and clearing it leaves the tree as it was.
  const search = page.getByRole('searchbox', { name: 'Search notes' });
  await search.fill('PIPEL');
  await expect(page.getByText('1 note matches “PIPEL”.')).toBeVisible();
  await expect(row(page, /^Note Retro, Work \/ Website/)).toBeVisible();
  await search.press('Escape');

  await row(page, 'Folder Work').focus();
  await page.keyboard.press('Delete');
  const dialog = page.getByRole('dialog', { name: 'Delete “Work”?' });
  await expect(dialog.getByText('1 nested folder')).toBeVisible();
  await expect(dialog.getByText('1 note', { exact: true })).toBeVisible();
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(row(page, 'Folder Work')).toBeVisible();
  await row(page, 'Folder Work').focus();
  await page.keyboard.press('Delete');
  await dialog.getByRole('button', { name: 'Delete folder' }).click();

  await expect(page.getByText('No notes yet')).toBeVisible();
  await expect(tabs(page)).toHaveCount(0);
  await page.reload();
  await expect(page.getByText('No notes yet')).toBeVisible();
});

test('images are resized in the text, and files are downloaded and removed', async ({
  page,
}) => {
  await register(page, uniqueEmail('files'));
  await page.goto('/notes');
  await newNote(page, 'Quotes');

  await pane(page)
    .getByLabel('Choose images')
    .setInputFiles({ name: 'sketch.png', mimeType: 'image/png', buffer: png });
  const image = editor(page).getByRole('img', { name: 'sketch.png' });
  await expect(image).toBeVisible();
  await expect
    .poll(() => image.evaluate((img: HTMLImageElement) => img.naturalWidth))
    .toBe(40);
  await image.click();
  await page.keyboard.press('Shift+ArrowLeft');
  await page.keyboard.press('Shift+ArrowLeft');
  await expect(editor(page).locator('.note-image')).toHaveAttribute(
    'style',
    /width: 80%/,
  );

  // Dragging the corner resizes it too.
  const handle = (await editor(page)
    .locator('.note-image-handle')
    .boundingBox())!;
  const frame = (await editor(page).boundingBox())!;
  await page.mouse.move(handle.x + 5, handle.y + 5);
  await page.mouse.down();
  await page.mouse.move(frame.x + frame.width / 2, handle.y + 5, { steps: 5 });
  await page.mouse.up();
  await expect(editor(page).locator('.note-image')).toHaveAttribute(
    'style',
    /width: 5\d%/,
  );

  await editor(page).locator('p').last().click();
  await pane(page)
    .getByLabel('Choose files to attach')
    .setInputFiles({
      name: 'Plumber quote.pdf',
      mimeType: 'application/pdf',
      buffer: Buffer.from('%PDF-1.7\nquote'),
    });
  const block = editor(page).locator('.note-file');
  await expect(block).toContainText('Plumber quote.pdf');
  await saved(page);
  await page.reload();
  await expect(editor(page).locator('.note-image')).toHaveAttribute(
    'style',
    /width: 5\d%/,
  );

  const [download] = await Promise.all([
    page.waitForEvent('download'),
    block.getByRole('link', { name: 'Download Plumber quote.pdf' }).click(),
  ]);
  expect(download.suggestedFilename()).toBe('Plumber quote.pdf');
  expect(readFileSync(await download.path(), 'utf8')).toBe('%PDF-1.7\nquote');

  // A file whose content is not what its name says is refused.
  await pane(page)
    .getByLabel('Choose images')
    .setInputFiles({
      name: 'fake.png',
      mimeType: 'image/png',
      buffer: Buffer.from('not an image'),
    });
  await expect(pane(page).getByRole('alert')).toContainText(
    'fake.png was not added.',
  );

  const address = await block
    .getByRole('link', { name: 'Download Plumber quote.pdf' })
    .getAttribute('href');
  await block.getByRole('button', { name: 'Remove Plumber quote.pdf' }).click();
  await page.getByRole('button', { name: 'Delete file' }).click();
  await expect(block).toHaveCount(0);
  await saved(page);
  expect((await page.request.get(address!)).status()).toBe(404);
  await page.reload();
  await expect(image).toBeVisible();
  await expect(editor(page).locator('.note-file')).toHaveCount(0);

  // The cross on a selected image removes it.
  await image.click();
  await pane(page)
    .getByRole('button', { name: 'Remove image sketch.png' })
    .click();
  await page.getByRole('button', { name: 'Delete file' }).click();
  await expect(image).toHaveCount(0);
  await saved(page);
});

test('a folder passes its project down, and deleting the project leaves everything with no project', async ({
  page,
}) => {
  await register(page, uniqueEmail('projects'));
  const project = await create(page, 'projects', { name: 'Website redesign' });
  await page.goto('/notes');
  await newFolder(page, 'Work');
  await row(page, 'Folder Work').focus();
  await newNote(page, 'Retro');
  await page.keyboard.type('Kept whatever happens.');
  await saved(page);

  await row(page, 'Folder Work').click({ button: 'right' });
  await page.getByRole('menuitem', { name: 'Associate with project…' }).click();
  await page.getByRole('radio', { name: 'A project' }).check();
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(
    pane(page).getByRole('button', { name: 'Project: Website redesign' }),
  ).toBeVisible();

  await page.goto(`/projects/${project.id}?tab=notes`);
  await expect(page.getByRole('table', { name: 'Notes' })).toContainText(
    'Retro',
  );
  await page.goBack();

  await pane(page)
    .getByRole('button', { name: /^Project: / })
    .click();
  await page.getByRole('radio', { name: 'No project' }).check();
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(
    pane(page).getByRole('button', { name: 'Project: None' }),
  ).toBeVisible();
  await pane(page)
    .getByRole('button', { name: /^Project: / })
    .click();
  await page.getByRole('radio', { name: /^Inherit from folder/ }).check();
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(
    pane(page).getByRole('button', { name: 'Project: Website redesign' }),
  ).toBeVisible();

  expect(
    (await send(page, 'DELETE', `/api/v1/projects/${project.id}`)).status(),
  ).toBe(204);
  await page.reload();

  await expect(
    pane(page).getByRole('button', { name: 'Project: None' }),
  ).toBeVisible();
  await expect(editor(page)).toContainText('Kept whatever happens.');
  await expect(
    row(page, 'Folder Work, none: No project (set here)'),
  ).toBeVisible();
});

test('a change in another window is never written over without asking', async ({
  page,
  context,
}) => {
  await register(page, uniqueEmail('conflict'));
  await page.goto('/notes');
  await newNote(page, 'Shared');
  const other = await context.newPage();
  await other.goto(page.url());
  await expect(title(other)).toHaveValue('Shared');

  await editor(other).click();
  await other.keyboard.type('From the other window.');
  await saved(other);
  await editor(page).click();
  await page.keyboard.type('From this window.');

  await expect(status(page)).toHaveText('Changed in another window');
  await page.getByRole('button', { name: 'Reload the latest version' }).click();
  await expect(editor(page)).toHaveText('From the other window.');
  await expect(page.locator('.note-recovered')).toContainText(
    'From this window.',
  );

  // The other way round: keep mine.
  await editor(other).click();
  await other.keyboard.press('Control+End');
  await other.keyboard.type(' More.');
  await saved(other);
  await editor(page).click();
  await page.keyboard.press('Control+End');
  await page.keyboard.type(' Mine wins.');
  await expect(status(page)).toHaveText('Changed in another window');
  await page.getByRole('button', { name: 'Keep my version…' }).click();
  await page.getByRole('button', { name: 'Replace it with mine' }).click();
  await saved(page);

  await other.reload();
  await expect(editor(other)).toHaveText('From the other window. Mine wins.');
});

test('the server refuses bodies over the limits and accepts a file at the limit', async ({
  page,
}) => {
  await register(page, uniqueEmail('limits'));
  const created = await send(page, 'POST', '/api/v1/notes', { title: 'Big' });
  const note = (await created.json()) as { id: string; version: string };
  const { token } = (await (
    await page.request.get('/api/v1/auth/antiforgery')
  ).json()) as { token: string };
  // Asked of the API itself: the development proxy reports a connection that the server closed early as its own error.
  const api = 'http://localhost:5013';
  const upload = (size: number) => {
    const buffer = Buffer.alloc(size);
    buffer.write('%PDF-1.7');
    return page.request.post(`${api}/api/v1/notes/${note.id}/attachments`, {
      headers: { 'X-XSRF-TOKEN': token },
      multipart: {
        file: { name: 'big.pdf', mimeType: 'application/pdf', buffer },
      },
    });
  };
  const limit = 25 * 1024 * 1024;

  expect((await upload(limit)).status()).toBe(201);
  expect((await upload(limit + 1)).status()).toBe(413);
  // Far over the limit, the server refuses on the declared length and may close the connection before the client has
  // finished sending, so the client sees either the answer or a reset.
  const far = await upload(limit + 1024 * 1024).then(
    (response) => response.status(),
    () => 413,
  );
  expect(far).toBe(413);
  const stored = (await (
    await page.request.get(`${api}/api/v1/notes/${note.id}`)
  ).json()) as { attachments: unknown[] };
  expect(stored.attachments).toHaveLength(1);
  const tooLarge = await send(page, 'PUT', `${api}/api/v1/notes/${note.id}`, {
    title: 'Big',
    version: note.version,
    content: {
      type: 'doc',
      content: [
        {
          type: 'paragraph',
          content: [{ type: 'text', text: 'a'.repeat(2 * 1024 * 1024) }],
        },
      ],
    },
  });
  expect(tooLarge.status()).toBe(413);
});

test('two users on one browser never see each other’s notes', async ({
  page,
}) => {
  const first = uniqueEmail('first');
  await register(page, first);
  await page.goto('/notes');
  await newNote(page, 'Private diary');
  await page.keyboard.type('Only mine.');
  await saved(page);
  const noteAddress = new URL(page.url()).pathname;
  const noteId = noteAddress.split('/').at(-1)!;
  await signOut(page);

  await register(page, uniqueEmail('second'));
  await page.goto('/notes');

  await expect(page.getByText('No notes yet')).toBeVisible();
  await expect(tabs(page)).toHaveCount(0);
  await page.getByRole('searchbox', { name: 'Search notes' }).fill('diary');
  await expect(page.getByText('No notes match “diary”.')).toBeVisible();
  expect((await page.request.get(`/api/v1/notes/${noteId}`)).status()).toBe(
    404,
  );
  await page.goto(noteAddress);
  await expect(page.getByText('This note no longer exists.')).toBeVisible();
  await signOut(page);

  await signIn(page, first);
  await page.goto(noteAddress);
  await expect(editor(page)).toContainText('Only mine.');
});
