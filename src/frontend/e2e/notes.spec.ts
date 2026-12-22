import { expect, test, type Page } from '@playwright/test';
import { FakeModules } from '../src/test/fakeModules';
import { textDoc } from '../src/test/fakeNotes';
import {
  accessibilityViolations,
  saveAppearance,
  scrollsSideways,
  stubbedUser,
  stubNotes,
  type Theme,
} from './support';

const me = stubbedUser.id;

const row = (page: Page, name: string | RegExp) =>
  page.getByRole('treeitem', { name });
const rows = (page: Page) =>
  page
    .getByRole('treeitem')
    .evaluateAll((items) =>
      items.map((item) => item.getAttribute('aria-label')),
    );
const editor = (page: Page) =>
  page.locator('.note-pane:not([hidden]) .note-content');
const saved = (page: Page) =>
  expect(
    page.locator('.note-pane:not([hidden])').getByTestId('save-status'),
  ).toHaveText(/^Saved /);
const tool = (page: Page, name: string) =>
  page
    .locator('.note-pane:not([hidden])')
    .getByRole('toolbar')
    .getByRole('button', { name, exact: true });

async function seed(page: Page) {
  const modules = new FakeModules();
  const notes = await stubNotes(page, modules);
  const reading = notes.addNote(me, { title: 'Reading list' });
  const work = notes.addFolder(me, { name: 'Work' });
  const web = notes.addFolder(me, {
    name: 'Website',
    parentFolderId: work.id,
  });
  const retro = notes.addNote(me, {
    title: 'Retro',
    folderId: web.id,
    text: 'The pipeline ran.',
  });
  const ideas = notes.addNote(me, { title: 'Ideas' });
  return { modules, notes, reading, work, web, retro, ideas };
}

/** Drags one row to a point on another, as a mouse does. */
async function drag(
  page: Page,
  from: string,
  to: string,
  where: 'top' | 'middle' | 'bottom',
) {
  const source = (await row(page, from).boundingBox())!;
  const target = (await row(page, to).boundingBox())!;
  const y = {
    top: target.y + 3,
    middle: target.y + target.height / 2,
    bottom: target.y + target.height - 3,
  }[where];
  await page.mouse.move(source.x + 60, source.y + source.height / 2);
  await page.mouse.down();
  await page.mouse.move(source.x + 70, source.y + source.height / 2 + 10, {
    steps: 3,
  });
  await page.mouse.move(target.x + 60, y, { steps: 8 });
  await page.mouse.up();
}

test.describe('Notes', () => {
  test('shows the two panels, saves what is typed and keeps the tabs after a reload', async ({
    page,
  }) => {
    const { notes, ideas } = await seed(page);
    await page.goto('/notes');
    await expect(page.getByRole('link', { name: 'Notes' })).toHaveAttribute(
      'aria-current',
      'page',
    );

    await row(page, 'Note Ideas').click();
    await editor(page).click();
    await page.keyboard.type('A weekly digest');
    await saved(page);
    await row(page, 'Note Reading list').click();
    await expect(page.getByRole('textbox', { name: 'Note title' })).toHaveValue(
      'Reading list',
    );
    await page.reload();

    const tabs = page.getByRole('navigation', { name: 'Open notes' });
    await expect(tabs.getByRole('listitem')).toHaveCount(2);
    await expect(tabs.locator('[aria-current="page"]')).toContainText(
      'Reading list',
    );
    await tabs.getByRole('button', { name: /^Ideas/ }).click();
    await expect(editor(page)).toContainText('A weekly digest');
    expect(ideas.id).toBeTruthy();
    expect(notes.notes).toHaveLength(3);
  });

  test('moves notes and folders by dragging, and never a folder into itself', async ({
    page,
  }) => {
    const { notes, work, web, ideas, reading } = await seed(page);
    await page.goto('/notes');
    await expect(row(page, 'Folder Work')).toBeVisible();

    // Into a folder.
    await drag(page, 'Note Ideas', 'Folder Work', 'middle');
    await expect.poll(() => ideas.folderId).toBe(work.id);
    await expect(row(page, 'Note Ideas')).toHaveAttribute('aria-level', '2');

    // Above everything at the root.
    await drag(page, 'Folder Work', 'Note Reading list', 'top');
    await expect.poll(async () => (await rows(page))[0]).toBe('Folder Work');
    expect(work.position).toBeLessThan(reading.position);

    // Into its own subfolder, which is not allowed.
    await drag(page, 'Folder Work', 'Folder Website', 'middle');
    await page.waitForTimeout(300);
    expect(work.parentFolderId).toBeNull();
    expect(web.parentFolderId).toBe(work.id);

    // Out to the top level, by the area that appears below the tree while dragging.
    const source = (await row(page, 'Folder Website').boundingBox())!;
    await page.mouse.move(source.x + 60, source.y + source.height / 2);
    await page.mouse.down();
    await page.mouse.move(source.x + 70, source.y + 30, { steps: 3 });
    const drop = (await page
      .getByText('Drop here to move to the top level')
      .boundingBox())!;
    await page.mouse.move(drop.x + 40, drop.y + drop.height / 2, { steps: 8 });
    await page.mouse.up();
    await expect.poll(() => web.parentFolderId).toBeNull();
    expect(notes.folders).toHaveLength(2);
  });

  test('formats text with the keyboard and toolbar, and each tab keeps its own undo history', async ({
    page,
  }) => {
    await seed(page);
    await page.goto('/notes');
    await row(page, 'Note Ideas').click();
    await editor(page).click();

    await page.keyboard.press('Control+b');
    await page.keyboard.type('Bold');
    await page.keyboard.press('Control+b');
    await page.keyboard.press('Enter');
    await tool(page, 'Checklist').click();
    await page.keyboard.type('Book sessions');
    await editor(page).getByRole('checkbox').check();
    await page.keyboard.press('Control+End');
    await page.keyboard.press('Enter');
    await page.keyboard.press('Enter');
    await tool(page, 'Insert table').click();
    await page.keyboard.type('Area');
    await page.keyboard.press('Tab');
    await page.keyboard.type('Owner');
    await saved(page);

    await expect(editor(page).locator('strong')).toHaveText('Bold');
    await expect(editor(page).getByRole('checkbox')).toBeChecked();
    await expect(editor(page).locator('th').nth(1)).toHaveText('Owner');

    await row(page, 'Note Reading list').click();
    await editor(page).click();
    await page.keyboard.type('Other');
    await page
      .getByRole('navigation', { name: 'Open notes' })
      .getByRole('button', { name: /^Ideas/ })
      .click();
    await editor(page).locator('th').nth(1).click();
    await page.keyboard.press('Control+z');

    await expect(editor(page).locator('th').nth(1)).not.toHaveText('Owner');
  });

  test('searches, opens a result and restores the tree', async ({ page }) => {
    await seed(page);
    await page.goto('/notes');
    const search = page.getByRole('searchbox', { name: 'Search notes' });

    await search.fill('PIPE');
    await expect(page.getByText('1 note matches “PIPE”.')).toBeVisible();
    await expect(row(page, /^Note Retro/)).toContainText('Work / Website');
    await search.press('ArrowDown');
    await expect(row(page, /^Note Retro/)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(editor(page)).toContainText('The pipeline ran.');
    await search.press('Escape');

    await expect(search).toHaveValue('');
    await expect(row(page, 'Note Reading list')).toBeVisible();
    // Opening the result revealed it, so its folders stay open.
    await expect(row(page, 'Note Retro')).toHaveAttribute('aria-level', '3');
  });

  test('works from the keyboard and the context menu', async ({ page }) => {
    const { ideas, web } = await seed(page);
    await page.goto('/notes');
    await row(page, 'Note Ideas').focus();

    await page.keyboard.press('Alt+ArrowUp');
    await expect
      .poll(async () => (await rows(page)).join())
      .toBe('Note Reading list,Note Ideas,Folder Work');
    await expect(row(page, 'Note Ideas')).toBeFocused();
    await page.keyboard.press('Control+m');
    await page.getByRole('radio', { name: 'Website' }).check();
    await page.getByRole('button', { name: 'Move' }).click();
    await expect.poll(() => ideas.folderId).toBe(web.id);

    await row(page, 'Folder Work').click({ button: 'right' });
    const menu = page.getByRole('menu', { name: 'Actions for Work' });
    await expect(menu).toBeVisible();
    await page.keyboard.press('End');
    await expect(
      menu.getByRole('menuitem', { name: 'Delete folder…' }),
    ).toBeFocused();
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('dialog', { name: 'Delete “Work”?' });
    await expect(dialog.getByText('2 notes')).toBeVisible();
    await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(dialog).toBeHidden();
    await expect(row(page, 'Folder Work')).toBeVisible();
  });

  for (const theme of ['light', 'dark'] as Theme[]) {
    test(`has no accessibility violations in the ${theme} theme`, async ({
      page,
    }) => {
      await saveAppearance(page, { theme, accent: 'blue' });
      const { modules, retro, work, ideas } = await seed(page);
      // Each kind of project marker is on screen: set here, inherited and none.
      const project = modules.addProject(me, { name: 'Website redesign' });
      Object.assign(work, { mode: 'project', projectId: project.id });
      ideas.mode = 'none';
      retro.content = {
        type: 'doc',
        content: [
          ...textDoc('Heading text').content!,
          {
            type: 'taskList',
            content: [
              {
                type: 'taskItem',
                attrs: { checked: true },
                content: textDoc('done').content,
              },
            ],
          },
        ],
      };
      await page.goto(`/notes/${retro.id}`);
      await expect(editor(page)).toContainText('done');
      expect(await accessibilityViolations(page)).toEqual([]);

      await page
        .getByRole('searchbox', { name: 'Search notes' })
        .fill('heading');
      await expect(page.getByText('1 note matches')).toBeVisible();
      expect(await accessibilityViolations(page)).toEqual([]);
      await page.getByRole('searchbox', { name: 'Search notes' }).fill('');

      await row(page, /^Folder Work/).click({ button: 'right' });
      expect(await accessibilityViolations(page)).toEqual([]);
      await page
        .getByRole('menuitem', { name: 'Associate with project…' })
        .click();
      await expect(page.getByRole('dialog')).toBeVisible();
      expect(await accessibilityViolations(page)).toEqual([]);
    });
  }

  test('shows the tree as a drawer on a narrow screen, without sideways scrolling', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 375, height: 700 });
    await seed(page);
    await page.goto('/notes');
    const browse = page.getByRole('button', { name: 'Browse notes' });
    await expect(row(page, 'Note Ideas')).toBeHidden();

    await browse.click();
    await expect(browse).toHaveAttribute('aria-expanded', 'true');
    await row(page, 'Note Ideas').click();

    await expect(row(page, 'Note Ideas')).toBeHidden();
    await expect(editor(page)).toBeVisible();
    expect(await scrollsSideways(page)).toBe(false);
    await browse.click();
    await page.keyboard.press('Escape');
    await expect(browse).toHaveAttribute('aria-expanded', 'false');
    expect(await accessibilityViolations(page)).toEqual([]);
  });
});
