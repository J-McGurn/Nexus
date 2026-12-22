import {
  act,
  fireEvent,
  screen,
  waitFor,
  within,
} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Editor, JSONContent } from '@tiptap/core';
import { beforeAll, describe, expect, it, vi } from 'vitest';
import { expectNoAccessibilityViolations } from '../../test/axe';
import {
  defaultAccount,
  otherAccount,
  stubApi,
  type FakeApi,
} from '../../test/fakeApi';
import { textDoc } from '../../test/fakeNotes';
import { jsonResponse } from '../../test/responses';
import { renderApp } from '../../test/renderApp';

const me = defaultAccount.id;
const savePath = /\/api\/v1\/notes\/[^/]+$/;
const patient = { timeout: 5000 };

// The page is loaded on demand. Loading it once here keeps each test's waits about the page, not about the loader.
beforeAll(async () => {
  await import('./NotesPage');
});

/** reading, Work (retro, Website), ideas. */
function seed() {
  const api = stubApi({ signedInAs: defaultAccount });
  const reading = api.notes.addNote(me, {
    title: 'Reading list',
    text: 'about pipelines',
  });
  const work = api.notes.addFolder(me, { name: 'Work' });
  const retro = api.notes.addNote(me, {
    title: 'Retro',
    folderId: work.id,
    text: 'the pipeline ran',
  });
  const web = api.notes.addFolder(me, {
    name: 'Website',
    parentFolderId: work.id,
  });
  const ideas = api.notes.addNote(me, { title: 'Ideas', text: 'a digest' });
  return { api, reading, work, retro, web, ideas };
}

const tree = () =>
  screen.findByRole('tree', { name: 'Folders and notes' }, patient);
const row = (name: string | RegExp) => screen.getByRole('treeitem', { name });
const rows = () =>
  screen
    .queryAllByRole('treeitem')
    .map((item) => item.getAttribute('aria-label'));
const openTabs = () =>
  within(screen.getByRole('navigation', { name: 'Open notes' }))
    .getAllByRole('listitem')
    .map((item) => item.querySelector('.note-tab-title')?.textContent);
const tab = (title: string) =>
  within(screen.getByRole('navigation', { name: 'Open notes' })).getByTitle(
    new RegExp(`/ ${title}$`),
  );

const pane = () =>
  document.querySelector<HTMLElement>('.note-pane:not([hidden])')!;
const titleField = () =>
  waitFor(() => {
    const field = within(pane()).getByRole('textbox', { name: 'Note title' });
    return field as HTMLInputElement;
  }, patient);
const editor = () =>
  waitFor(() => {
    const element = pane().querySelector('.note-content');
    return (element as HTMLElement & { editor: Editor }).editor;
  }, patient);
const saveStatus = () => within(pane()).getByTestId('save-status').textContent;

async function write(text: string) {
  const current = await editor();
  act(() => {
    current.commands.setContent(textDoc(text), { emitUpdate: true });
  });
  return current;
}

const puts = (api: FakeApi) => api.matching('PUT', savePath);

describe('the tree', () => {
  it('shows folders and notes together, in their order, with folders closed', async () => {
    seed();
    renderApp('/notes');
    await tree();

    expect(rows()).toEqual(['Note Reading list', 'Folder Work', 'Note Ideas']);
    expect(
      screen.getByText('Open a note from the tree, or create one.'),
    ).toBeVisible();
    expect(row('Folder Work')).toHaveAttribute('aria-expanded', 'false');
  });

  it('opens and closes a folder on a click, and remembers it', async () => {
    const user = userEvent.setup();
    seed();
    const first = renderApp('/notes');
    await tree();

    await user.click(row('Folder Work'));
    expect(rows()).toEqual([
      'Note Reading list',
      'Folder Work',
      'Note Retro',
      'Folder Website',
      'Note Ideas',
    ]);
    expect(row('Note Retro')).toHaveAttribute('aria-level', '2');
    first.unmount();

    renderApp('/notes');
    await tree();
    expect(row('Folder Work')).toHaveAttribute('aria-expanded', 'true');
  });

  it('says so when there is nothing yet, and when it cannot be loaded', async () => {
    const api = stubApi({ signedInAs: defaultAccount });
    api.once('GET', /notes\/tree/, () =>
      jsonResponse(
        { title: 'Down', status: 500 },
        { status: 500 },
        'application/problem+json',
      ),
    );
    const user = userEvent.setup();
    renderApp('/notes');

    await user.click(
      await screen.findByRole('button', { name: 'Retry' }, patient),
    );

    expect(await screen.findByText('No notes yet')).toBeInTheDocument();
  });

  it('moves focus with the arrow keys and opens with Enter', async () => {
    const user = userEvent.setup();
    const { retro } = seed();
    renderApp('/notes');
    await tree();
    row('Note Reading list').focus();

    await user.keyboard('{ArrowDown}');
    expect(row('Folder Work')).toHaveFocus();
    await user.keyboard('{ArrowRight}{ArrowRight}');
    expect(row('Note Retro')).toHaveFocus();
    await user.keyboard('{ArrowLeft}');
    expect(row('Folder Work')).toHaveFocus();
    await user.keyboard('{End}');
    expect(row('Note Ideas')).toHaveFocus();
    await user.keyboard('{Home}{ArrowDown}{ArrowDown}{Enter}');

    expect(await titleField()).toHaveValue('Retro');
    expect(screen.getByTestId('location')).toHaveTextContent(
      `/notes/${retro.id}`,
    );
  });
});

describe('creating, renaming and deleting', () => {
  it('creates a note in the selected folder with its title ready to type, and saves what is typed', async () => {
    const user = userEvent.setup();
    const { api, work } = seed();
    renderApp('/notes');
    await tree();
    await user.click(row('Folder Work'));

    await user.click(
      screen.getByRole('button', { name: 'New note or folder' }),
    );
    await user.click(screen.getByRole('menuitem', { name: 'New note' }));

    const title = await titleField();
    await waitFor(() => expect(title).toHaveFocus());
    expect(title.selectionEnd).toBe('Untitled note'.length);
    await user.keyboard('Plan');
    expect(row('Note Plan')).toBeInTheDocument();
    expect(openTabs()).toEqual(['Plan']);
    await user.tab();

    await waitFor(() => expect(saveStatus()).toMatch(/^Saved/));
    const created = api.notes.notes.find((note) => note.title === 'Plan')!;
    expect(created.folderId).toBe(work.id);
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull();
  });

  it('creates a folder by naming it in place, and gives up on Escape', async () => {
    const user = userEvent.setup();
    const { api } = seed();
    renderApp('/notes');
    await tree();

    await user.click(
      screen.getByRole('button', { name: 'New note or folder' }),
    );
    await user.click(screen.getByRole('menuitem', { name: 'New folder' }));
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('textbox', { name: 'Folder name' })).toBeNull();
    expect(api.matching('POST', /note-folders/)).toHaveLength(0);

    await user.click(
      screen.getByRole('button', { name: 'New note or folder' }),
    );
    await user.click(screen.getByRole('menuitem', { name: 'New folder' }));
    await user.keyboard('Archive{Enter}');

    await waitFor(() => expect(row('Folder Archive')).toHaveFocus());
    expect(rows().at(-1)).toBe('Folder Archive');
  });

  it('renames with F2, and keeps the old name for an empty one', async () => {
    const user = userEvent.setup();
    const { work } = seed();
    renderApp('/notes');
    await tree();
    row('Folder Work').focus();

    await user.keyboard('{F2}');
    await user.clear(screen.getByRole('textbox', { name: 'Folder name' }));
    await user.keyboard('{Enter}');
    expect(await screen.findByText(/A name is required/)).toBeInTheDocument();

    row('Folder Work').focus();
    await user.keyboard('{F2}Office{Enter}');

    await waitFor(() => expect(row('Folder Office')).toBeInTheDocument());
    expect(work.name).toBe('Office');
  });

  it('counts what a folder holds before deleting it, and closes its open notes', async () => {
    const user = userEvent.setup();
    const { api, retro } = seed();
    renderApp(`/notes/${retro.id}`);
    await tree();
    await titleField();
    row('Folder Work').focus();

    await user.keyboard('{Delete}');
    const dialog = screen.getByRole('dialog', { name: 'Delete “Work”?' });
    expect(await within(dialog).findByText('1 nested folder')).toBeVisible();
    expect(within(dialog).getByText('1 note')).toBeVisible();
    expect(within(dialog).getByText('0 attachments')).toBeVisible();
    expect(within(dialog).getByText(/1 open tab will be closed/)).toBeVisible();
    await waitFor(() =>
      expect(
        within(dialog).getByRole('button', { name: 'Cancel' }),
      ).toHaveFocus(),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(api.notes.folders).toHaveLength(2);

    row('Folder Work').focus();
    await user.keyboard('{Delete}');
    await user.click(
      await screen.findByRole('button', { name: 'Delete folder' }),
    );

    await waitFor(() =>
      expect(rows()).toEqual(['Note Reading list', 'Note Ideas']),
    );
    expect(screen.queryByRole('navigation', { name: 'Open notes' })).toBeNull();
    await waitFor(() =>
      expect(screen.getByTestId('location')).toHaveTextContent(/\/notes$/),
    );
  });

  it('asks before deleting a note, and keeps the note and its tab when that fails', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await titleField();
    api.once('DELETE', savePath, () => {
      throw new TypeError('Failed to fetch');
    });

    row('Note Ideas').focus();
    await user.keyboard('{Delete}');
    await user.click(screen.getByRole('button', { name: 'Delete note' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The note was not deleted.',
    );
    expect(openTabs()).toEqual(['Ideas']);

    await user.click(screen.getByRole('button', { name: 'Delete note' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(api.notes.notes.map((note) => note.title)).not.toContain('Ideas');
    expect(screen.queryByRole('navigation', { name: 'Open notes' })).toBeNull();
  });

  it('offers the same actions from a menu on each row', async () => {
    const user = userEvent.setup();
    seed();
    renderApp('/notes');
    await tree();
    row('Folder Work').focus();

    await user.keyboard('{Shift>}{F10}{/Shift}');

    const menu = screen.getByRole('menu', { name: 'Actions for Work' });
    expect(
      within(menu)
        .getAllByRole('menuitem')
        .map((item) => item.textContent),
    ).toEqual([
      'New note here',
      'New subfolder',
      'Rename',
      'Associate with project…',
      'Move to…',
      'Delete folder…',
    ]);
    expect(
      within(menu).getByRole('menuitem', { name: 'New note here' }),
    ).toHaveFocus();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).toBeNull();
    expect(row('Folder Work')).toHaveFocus();
  });
});

describe('moving', () => {
  it('reorders with Alt and the arrows', async () => {
    const user = userEvent.setup();
    seed();
    renderApp('/notes');
    await tree();
    row('Note Ideas').focus();

    await user.keyboard('{Alt>}{ArrowUp}{/Alt}');

    await waitFor(() =>
      expect(rows()).toEqual([
        'Note Reading list',
        'Note Ideas',
        'Folder Work',
      ]),
    );
    await waitFor(() => expect(row('Note Ideas')).toHaveFocus());
  });

  it('moves into a folder through the Move to dialog, which never offers a folder its own insides', async () => {
    const user = userEvent.setup();
    const { api, web, work, ideas } = seed();
    renderApp('/notes');
    await tree();

    row('Folder Work').focus();
    await user.keyboard('{Control>}m{/Control}');
    expect(
      within(screen.getByRole('dialog'))
        .getAllByRole('radio')
        .map((radio) => radio.closest('label')?.textContent),
    ).toEqual(['Top level']);
    await user.click(screen.getByRole('button', { name: 'Cancel' }));

    row('Note Ideas').focus();
    await user.keyboard('{Control>}m{/Control}');
    await user.click(screen.getByRole('radio', { name: 'Website' }));
    await user.click(screen.getByRole('button', { name: 'Move' }));

    // Announced, not shown: the tree already shows where the note went.
    expect(
      await screen.findByText('Moved “Ideas” into “Website”.'),
    ).toHaveClass('visually-hidden');
    expect(ideas.folderId).toBe(web.id);
    expect(web.parentFolderId).toBe(work.id);
    expect(api.matching('POST', /move/)).toHaveLength(1);
  });
});

describe('search', () => {
  it('filters the tree to the matches with where they are, and puts the tree back when cleared', async () => {
    const user = userEvent.setup();
    seed();
    renderApp('/notes');
    await tree();
    const field = screen.getByRole('searchbox', { name: 'Search notes' });

    await user.type(field, 'PIPELINE');

    expect(
      await screen.findByText('2 notes match “PIPELINE”.'),
    ).toBeInTheDocument();
    expect(rows()).toEqual([
      'Note Reading list, Top level, about pipelines',
      'Folder Work',
      'Note Retro, Work, the pipeline ran',
    ]);
    expect(row(/^Note Retro/).querySelector('mark')).toHaveTextContent(
      'pipeline',
    );

    await user.keyboard('{Escape}');

    expect(field).toHaveValue('');
    expect(rows()).toEqual(['Note Reading list', 'Folder Work', 'Note Ideas']);
    expect(row('Folder Work')).toHaveAttribute('aria-expanded', 'false');
  });

  it('opens a result, and says when nothing matches', async () => {
    const user = userEvent.setup();
    seed();
    renderApp('/notes');
    await tree();
    const field = screen.getByRole('searchbox', { name: 'Search notes' });

    await user.type(field, 'zzz');
    expect(
      await screen.findByText('No notes match “zzz”.'),
    ).toBeInTheDocument();

    await user.clear(field);
    await user.type(field, 'ran');
    await screen.findByText('1 note matches “ran”.');
    await user.click(row(/^Note Retro/));

    expect(await titleField()).toHaveValue('Retro');
  });
});

describe('tabs', () => {
  it('opens one tab for each note, and closes them', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp('/notes');
    await tree();

    await user.click(row('Note Reading list'));
    await titleField();
    await user.click(row('Note Ideas'));
    await waitFor(async () => expect(await titleField()).toHaveValue('Ideas'));
    await user.click(row('Note Reading list'));

    expect(openTabs()).toEqual(['Reading list', 'Ideas']);
    expect(tab('Reading list')).toHaveAttribute('aria-current', 'page');

    await user.click(
      screen.getByRole('button', { name: 'Close Reading list' }),
    );

    await waitFor(() => expect(openTabs()).toEqual(['Ideas']));
    expect(screen.getByTestId('location')).toHaveTextContent(ideas.id);
    tab('Ideas').focus();
    await user.keyboard('{Delete}');
    await waitFor(() =>
      expect(
        screen.queryByRole('navigation', { name: 'Open notes' }),
      ).toBeNull(),
    );
  });

  it('keeps unsaved text when switching tabs', async () => {
    const user = userEvent.setup();
    const { api, reading } = seed();
    renderApp('/notes');
    await tree();
    await user.click(row('Note Reading list'));
    const first = await write('changed words');
    await user.click(row('Note Ideas'));
    await waitFor(async () => expect(await titleField()).toHaveValue('Ideas'));
    await user.click(row('Note Reading list'));

    expect(first.getText()).toBe('changed words');
    await waitFor(() => expect(reading.content).toEqual(first.getJSON()));
    expect(puts(api)).toHaveLength(1);
  });

  it('brings the open tabs back, without those whose notes have gone', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    const first = renderApp('/notes');
    await tree();
    await user.click(row('Note Reading list'));
    await titleField();
    await user.click(row('Note Ideas'));
    await waitFor(async () => expect(await titleField()).toHaveValue('Ideas'));
    first.unmount();
    api.notes.notes = api.notes.notes.filter((note) => note.id === ideas.id);

    renderApp('/notes');

    await tree();
    await waitFor(() => expect(openTabs()).toEqual(['Ideas']));
    expect(await titleField()).toHaveValue('Ideas');
  });

  it('keeps no more than twelve open', async () => {
    const user = userEvent.setup();
    const api = stubApi({ signedInAs: defaultAccount });
    for (let index = 1; index <= 13; index += 1) {
      api.notes.addNote(me, { title: `N${index}` });
    }
    renderApp('/notes');
    await tree();

    for (let index = 1; index <= 13; index += 1) {
      await user.click(row(`Note N${index}`));
      await waitFor(async () =>
        expect(await titleField()).toHaveValue(`N${index}`),
      );
    }

    await waitFor(() => expect(openTabs()).toHaveLength(12));
    expect(openTabs()).not.toContain('N1');
  }, 30_000);

  it('does not show one account the notes left open by another', async () => {
    const user = userEvent.setup();
    const { api, reading } = seed();
    const first = renderApp('/notes');
    await tree();
    await user.click(row('Note Reading list'));
    await titleField();
    first.unmount();
    api.current = api.accounts.get(otherAccount.email)!;

    renderApp('/notes');

    expect(await screen.findByText('No notes yet', {}, patient)).toBeVisible();
    expect(screen.queryByRole('navigation', { name: 'Open notes' })).toBeNull();
    expect(screen.getByTestId('location')).not.toHaveTextContent(reading.id);
  });
});

describe('saving', () => {
  it('shows a failed save, retries it, and clears the warning when it works', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    api.once('PUT', savePath, () => {
      throw new TypeError('Failed to fetch');
    });

    await write('not yet');

    await waitFor(() => expect(saveStatus()).toBe('Save failed'), patient);
    expect(within(pane()).getByRole('alert')).toHaveTextContent(
      'kept in this browser',
    );
    await user.click(within(pane()).getByRole('button', { name: 'Retry' }));

    await waitFor(() => expect(saveStatus()).toMatch(/^Saved/));
    expect(within(pane()).queryByRole('alert')).toBeNull();
  });

  it('asks what to do when the note changed elsewhere', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await editor();
    ideas.content = textDoc('from the other window');
    api.notes.touch(ideas);

    await write('from this window');
    await waitFor(
      () => expect(saveStatus()).toBe('Changed in another window'),
      patient,
    );
    expect((await editor()).isEditable).toBe(false);

    await user.click(screen.getByRole('button', { name: 'Keep my version…' }));
    await user.click(
      screen.getByRole('button', { name: 'Replace it with mine' }),
    );

    await waitFor(() => expect(saveStatus()).toMatch(/^Saved/));
    expect(JSON.stringify(ideas.content)).toContain('from this window');
  });

  it('can take the other version instead, keeping the text that was here', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await editor();
    ideas.content = textDoc('from the other window');
    api.notes.touch(ideas);
    await write('from this window');

    await user.click(
      await screen.findByRole(
        'button',
        { name: 'Reload the latest version' },
        patient,
      ),
    );

    await waitFor(async () =>
      expect((await editor()).getText()).toBe('from the other window'),
    );
    expect(pane().querySelector('.note-recovered')).toHaveTextContent(
      'from this window',
    );
  });

  it('will not close a tab whose note cannot be saved, and needs a title', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await user.clear(await titleField());

    expect(within(pane()).getByText('Title is required')).toBeVisible();
    expect(saveStatus()).toBe('Not saved: title required');
    await user.click(screen.getByRole('button', { name: 'Close Ideas' }));

    expect(await screen.findByText(/so its tab stays open/)).toBeVisible();
    expect(openTabs()).toHaveLength(1);
  });

  it('warns before signing out with a note that cannot be saved', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await user.clear(await titleField());

    await user.click(screen.getByRole('button', { name: 'Account' }));
    await user.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(
      await screen.findByText(/Some notes are not saved/),
    ).toBeInTheDocument();
    expect(api.current).not.toBeNull();
    await user.click(screen.getByRole('button', { name: 'Sign out anyway' }));
    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    expect(
      window.localStorage.getItem(`nexus.notes.workspace.${me}`),
    ).toBeNull();
    expect(
      window.localStorage.getItem(`nexus.notes.draft.${me}.${ideas.id}`),
    ).not.toBeNull();
  });
});

describe('the editor', () => {
  it('applies each kind of formatting from the toolbar', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();
    const bar = within(pane()).getByRole('toolbar', { name: 'Formatting' });
    const press = (name: string) =>
      user.click(within(bar).getByRole('button', { name }));
    act(() => {
      current.commands.selectAll();
    });

    for (const name of ['Bold', 'Italic', 'Underline', 'Strikethrough']) {
      await press(name);
      expect(within(bar).getByRole('button', { name })).toHaveAttribute(
        'aria-pressed',
        'true',
      );
    }
    await press('H2 (heading 2)');
    await press('Align centre');
    expect(current.getJSON().content?.[0]).toMatchObject({
      type: 'heading',
      attrs: { level: 2, textAlign: 'center' },
    });
    await press('Text (paragraph)');
    for (const [name, type] of [
      ['Bulleted list', 'bulletList'],
      ['Numbered list', 'orderedList'],
      ['Checklist', 'taskList'],
    ] as const) {
      await press(name);
      expect(current.getJSON().content?.[0]?.type).toBe(type);
    }
    // Changes made close together are undone together.
    const formatted = current.getJSON();
    await press('Undo');
    expect(current.getJSON()).not.toEqual(formatted);
    await press('Redo');
    expect(current.getJSON()).toEqual(formatted);
  });

  it('inserts a table and changes its rows and columns, only while inside it', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();
    const bar = within(pane()).getByRole('toolbar', { name: 'Formatting' });
    const button = (name: string) => within(bar).getByRole('button', { name });
    expect(button('Add row')).toBeDisabled();

    await user.click(button('Insert table'));
    const size = () => {
      const document: JSONContent = current.getJSON();
      const table = document.content!.find((node) => node.type === 'table')!;
      return [table.content!.length, table.content![0]!.content!.length];
    };
    expect(size()).toEqual([3, 3]);
    await user.click(button('Add row'));
    await user.click(button('Add column'));
    expect(size()).toEqual([4, 4]);
    await user.click(button('Delete row'));
    await user.click(button('Delete column'));
    expect(size()).toEqual([3, 3]);
    await user.click(button('Delete table'));
    expect(
      current.getJSON().content!.some((node) => node.type === 'table'),
    ).toBe(false);
  });

  it('accepts web and mail links only', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();
    act(() => {
      current.commands.selectAll();
    });
    await user.click(within(pane()).getByRole('button', { name: 'Link' }));
    const address = screen.getByRole('textbox', { name: 'Link address' });

    await user.type(address, 'javascript:alert(1)');
    await user.click(screen.getByRole('button', { name: 'Save link' }));
    expect(screen.getByText(/starts with https/)).toBeInTheDocument();

    await user.clear(address);
    await user.type(address, 'https://example.com/board');
    await user.click(screen.getByRole('button', { name: 'Save link' }));

    expect(current.getJSON().content?.[0]?.content?.[0]?.marks).toMatchObject([
      { type: 'link', attrs: { href: 'https://example.com/board' } },
    ]);
  });

  it('leaves out of a paste what a note cannot hold', async () => {
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();

    act(() => {
      current.commands.selectAll();
      current.view.pasteHTML(
        '<p><a href="javascript:alert(1)" title="t" class="c">bad</a> <a href="https://example.com" class="c">good</a></p>' +
          '<img src="https://example.com/x.png"><img data-attachment-id="00000000-0000-7000-8000-999999999999">' +
          '<table><tr><td colspan="3"><h1>cell</h1></td></tr></table><script>alert(1)</script>',
        // jsdom has no clipboard events, and the editor does not read this one.
        new Event('paste') as ClipboardEvent,
      );
    });

    const json = JSON.stringify(current.getJSON());
    expect(json).not.toContain('javascript:');
    expect(json).not.toContain('"image"');
    expect(json).not.toContain('"class":"c"');
    expect(json).not.toContain('"colspan":3');
    expect(json).toContain('https://example.com');
  });
});

describe('attachments', () => {
  it('adds a file as a block, and removing it deletes the stored file', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await editor();

    await user.upload(
      within(pane()).getByLabelText('Choose files to attach'),
      new File(['%PDF-1.7'], 'Quote.pdf', { type: 'application/pdf' }),
    );

    const block = await waitFor(() => {
      const element = pane().querySelector<HTMLElement>('.note-file');
      expect(element).not.toBeNull();
      return element!;
    }, patient);
    expect(block).toHaveTextContent('Quote.pdf');
    expect(block).toHaveTextContent('PDF · 8 bytes');
    expect(
      within(block).getByRole('link', { name: 'Download Quote.pdf' }),
    ).toHaveAttribute('download', 'Quote.pdf');
    await waitFor(
      () => expect(JSON.stringify(ideas.content)).toContain('attachment'),
      patient,
    );

    await user.click(
      within(block).getByRole('button', { name: 'Remove Quote.pdf' }),
    );
    await user.click(screen.getByRole('button', { name: 'Delete file' }));

    await waitFor(() => expect(ideas.attachments).toHaveLength(0));
    expect(pane().querySelector('.note-file')).toBeNull();
    await waitFor(
      () => expect(JSON.stringify(ideas.content)).not.toContain('attachmentId'),
      patient,
    );
    expect(api.matching('DELETE', /attachments/)).toHaveLength(1);
  });

  it('adds an image into the text, and refuses a type or size that is not accepted', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();
    const images = within(pane()).getByLabelText('Choose images');

    await user.upload(images, new File(['<svg/>'], 'vector.svg'));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'vector.svg was not added.',
    );
    const large = new File(['x'], 'large.png');
    Object.defineProperty(large, 'size', { value: 10 * 1024 * 1024 + 1 });
    await user.upload(images, large);
    expect(screen.getAllByRole('alert')[1]).toHaveTextContent(
      'at most 10.0 MB',
    );
    expect(api.matching('POST', /attachments/)).toHaveLength(0);

    await user.upload(images, new File(['png'], 'sketch.png'));

    await waitFor(
      () =>
        expect(
          current.getJSON().content!.some((node) => node.type === 'image'),
        ).toBe(true),
      patient,
    );
    expect(
      within(pane()).getByRole('img', { name: 'sketch.png' }),
    ).toHaveAttribute('src', expect.stringContaining('/attachments/'));
  });
});

describe('projects', () => {
  it('passes a folder’s project down, lets a note override it, and shows both', async () => {
    const user = userEvent.setup();
    const { api, work, retro } = seed();
    const web = api.modules.addProject(me, { name: 'Website redesign' });
    renderApp(`/notes/${retro.id}`);
    await tree();
    await titleField();

    row('Folder Work').focus();
    await user.keyboard('{Shift>}{F10}{/Shift}');
    await user.click(
      screen.getByRole('menuitem', { name: 'Associate with project…' }),
    );
    await user.click(screen.getByRole('radio', { name: 'A project' }));
    await screen.findByRole('option', { name: 'Website redesign' });
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(work.projectId).toBe(web.id));
    expect(
      await screen.findByRole('treeitem', {
        name: 'Note Retro, WEB: Project Website redesign (inherited)',
      }),
    ).toBeInTheDocument();
    expect(
      within(pane()).getByRole('button', { name: 'Project: Website redesign' }),
    ).toBeInTheDocument();

    await user.click(
      within(pane()).getByRole('button', { name: /^Project: / }),
    );
    expect(
      screen.getByRole('radio', {
        name: 'Inherit from folder (currently: Website redesign)',
      }),
    ).toBeChecked();
    await user.click(screen.getByRole('radio', { name: 'No project' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(retro.mode).toBe('none'));
    await waitFor(() =>
      expect(
        within(pane()).getByRole('button', { name: 'Project: None' }),
      ).toBeInTheDocument(),
    );
  });
});

describe('one account at a time', () => {
  async function signInAs(
    user: ReturnType<typeof userEvent.setup>,
    account: typeof defaultAccount,
  ) {
    await user.type(screen.getByLabelText(/Email address/), account.email);
    await user.type(screen.getByLabelText(/^Password/), account.password);
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await screen.findByRole('main', {}, patient);
    await waitFor(() =>
      expect(screen.getByTestId('location')).not.toHaveTextContent('sign-in'),
    );
  }

  /** Types, and lets the session end before the text is sent, which happens on leaving Notes. */
  async function expireWithUnsavedText(
    user: ReturnType<typeof userEvent.setup>,
  ) {
    const seeded = seed();
    renderApp(`/notes/${seeded.ideas.id}`);
    await tree();
    await write('private words');
    seeded.api.expireSession();
    await user.click(screen.getByRole('link', { name: 'Home' }));
    await screen.findByRole('heading', { level: 1, name: 'Sign in' }, patient);
    return seeded;
  }

  const lookAway = () =>
    act(async () => {
      window.dispatchEvent(new Event('blur'));
    });

  it('never sends the text of an ended session under the next account', async () => {
    const user = userEvent.setup();
    const { api } = await expireWithUnsavedText(user);
    const sent = puts(api).length;

    await signInAs(user, otherAccount);
    await lookAway();

    expect(puts(api)).toHaveLength(sent);
  });

  it('saves it once the same account is signed in again', async () => {
    const user = userEvent.setup();
    const { ideas } = await expireWithUnsavedText(user);

    await signInAs(user, defaultAccount);

    await waitFor(() =>
      expect(ideas.content).toEqual(textDoc('private words')),
    );
  });
});

describe('what a deleted note leaves behind', () => {
  const draftKey = (id: string) => `nexus.notes.draft.${me}.${id}`;
  const keep = (id: string) =>
    window.localStorage.setItem(draftKey(id), '{"title":"Kept"}');

  it('removes the kept text of a note that was never opened', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    keep(ideas.id);
    renderApp('/notes');
    await tree();

    row('Note Ideas').focus();
    await user.keyboard('{Delete}');
    await user.click(screen.getByRole('button', { name: 'Delete note' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(window.localStorage.getItem(draftKey(ideas.id))).toBeNull();
  });

  it('removes the kept text of the notes inside a deleted folder', async () => {
    const user = userEvent.setup();
    const { retro } = seed();
    keep(retro.id);
    renderApp('/notes');
    await tree();

    row('Folder Work').focus();
    await user.keyboard('{Delete}');
    const dialog = screen.getByRole('dialog');
    await within(dialog).findByText('1 note');
    await user.click(
      within(dialog).getByRole('button', { name: 'Delete folder' }),
    );

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(window.localStorage.getItem(draftKey(retro.id))).toBeNull();
  });
});

describe('a change made elsewhere', () => {
  it('names a tab that is not on screen as the tree does', async () => {
    const user = userEvent.setup();
    const { api, reading, work } = seed();
    renderApp(`/notes/${reading.id}`);
    await tree();
    await titleField();
    await user.click(row('Note Ideas'));
    await waitFor(() => expect(openTabs()).toHaveLength(2));

    reading.title = 'Books';
    api.notes.touch(reading);
    // Any change made here reads the tree again.
    row('Folder Work').focus();
    await user.keyboard('{F2}Office{Enter}');
    await waitFor(() => expect(work.name).toBe('Office'));

    await waitFor(
      () => expect(openTabs()).toEqual(['Books', 'Ideas']),
      patient,
    );
    expect(row('Note Books')).toBeInTheDocument();
  });
});

describe('counting what a folder holds', () => {
  it('waits without claiming to delete, and can be tried again', async () => {
    const user = userEvent.setup();
    const { api } = seed();
    renderApp('/notes');
    await tree();
    api.once('GET', /deletion-summary/, () => {
      throw new TypeError('Failed to fetch');
    });

    row('Folder Work').focus();
    await user.keyboard('{Delete}');
    const dialog = screen.getByRole('dialog');

    expect(
      await within(dialog).findByText(/could not be counted/),
    ).toBeVisible();
    const confirm = within(dialog).getByRole('button', {
      name: 'Delete folder',
    });
    expect(confirm).toBeDisabled();
    await user.click(within(dialog).getByRole('button', { name: 'Try again' }));

    expect(await within(dialog).findByText('1 note')).toBeVisible();
    expect(confirm).toBeEnabled();
  });
});

describe('table limits', () => {
  const table = (rows: number, columns: number) =>
    `<table>${`<tr>${'<td>x</td>'.repeat(columns)}</tr>`.repeat(rows)}</table>`;
  const paste = (current: Editor, html: string) =>
    act(() => {
      current.view.pasteHTML(html, new Event('paste') as ClipboardEvent);
    });
  const tables = (current: Editor) =>
    current.getJSON().content!.filter((node) => node.type === 'table');

  it('leaves out a pasted table that a note cannot hold, and says so', async () => {
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();

    paste(current, table(51, 2));
    paste(current, table(2, 11));

    expect(tables(current)).toHaveLength(0);
    expect(
      within(pane()).getByText(/at most 50 rows and 10 columns/),
    ).toBeVisible();
    paste(current, table(50, 10));
    expect(tables(current)).toHaveLength(1);
  });

  it('lets a table that is already too large be made smaller', async () => {
    const { api, ideas } = seed();
    const cell = { type: 'tableCell', content: [{ type: 'paragraph' }] };
    api.notes.notes.find((note) => note.id === ideas.id)!.content = {
      type: 'doc',
      content: [
        {
          type: 'table',
          content: [{ type: 'tableRow', content: Array(12).fill(cell) }],
        },
      ],
    };
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();

    act(() => {
      current.chain().setTextSelection(4).deleteColumn().run();
    });

    expect(current.state.doc.firstChild!.firstChild!.childCount).toBe(11);
  });
});

describe('resizing an image', () => {
  it('changes the note once, when the corner is let go', async () => {
    const { ideas } = seed();
    const id = '00000000-0000-7000-8000-000000000999';
    ideas.attachments.push({
      id,
      fileName: 'sketch.png',
      kind: 'image',
      contentType: 'image/png',
      sizeBytes: 3,
      createdUtc: '2026-01-01T12:00:00.000Z',
    });
    ideas.content = {
      type: 'doc',
      content: [
        { type: 'image', attrs: { attachmentId: id } },
        { type: 'paragraph' },
      ],
    };
    renderApp(`/notes/${ideas.id}`);
    await tree();
    const current = await editor();
    // jsdom lays nothing out, so the widths that a drag is worked out from are given.
    const width = vi
      .spyOn(Element.prototype, 'clientWidth', 'get')
      .mockReturnValue(1000);
    const box = vi
      .spyOn(HTMLImageElement.prototype, 'getBoundingClientRect')
      .mockReturnValue(new DOMRect(0, 0, 1000, 500));
    const widthOfImage = () =>
      current.getJSON().content![0]!.attrs!.width as number | null;

    act(() => {
      current.commands.setNodeSelection(0);
    });
    const handle = await waitFor(() => {
      const element = pane().querySelector<HTMLElement>('.note-image-handle');
      expect(element).not.toBeNull();
      return element!;
    });
    handle.setPointerCapture = () => {};
    fireEvent.pointerDown(handle, { pointerId: 1, clientX: 1000 });
    for (const clientX of [900, 800, 700, 600, 500]) {
      fireEvent.pointerMove(handle, { pointerId: 1, clientX });
    }
    expect(widthOfImage()).toBeNull();
    fireEvent.pointerUp(handle, { pointerId: 1, clientX: 500 });

    expect(widthOfImage()).toBe(50);
    act(() => {
      current.commands.undo();
    });
    expect(widthOfImage()).toBeNull();
    width.mockRestore();
    box.mockRestore();
  });
});

describe('accessibility', () => {
  it('has no violations with the tree and a note open, with a dialog and a menu', async () => {
    const user = userEvent.setup();
    const { ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await editor();
    await user.click(row('Folder Work'));
    await expectNoAccessibilityViolations();

    row('Folder Work').focus();
    await user.keyboard('{Shift>}{F10}{/Shift}');
    await expectNoAccessibilityViolations();
    await user.keyboard('{Escape}');
    await user.keyboard('{Delete}');
    await screen.findByText('1 nested folder');
    await expectNoAccessibilityViolations();
  });

  it('has no violations while empty, searching or in conflict', async () => {
    const user = userEvent.setup();
    const { api, ideas } = seed();
    renderApp(`/notes/${ideas.id}`);
    await tree();
    await editor();
    await user.type(
      screen.getByRole('searchbox', { name: 'Search notes' }),
      'pipeline',
    );
    await screen.findByText('2 notes match “pipeline”.');
    await expectNoAccessibilityViolations();

    ideas.content = textDoc('other');
    api.notes.touch(ideas);
    await write('mine');
    await screen.findByRole(
      'button',
      { name: 'Reload the latest version' },
      patient,
    );
    await expectNoAccessibilityViolations();
  });
});
