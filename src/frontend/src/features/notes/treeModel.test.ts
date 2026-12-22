import { describe, expect, it } from 'vitest';
import type { NoteFolder, NoteSummary, ProjectAssociation } from './api';
import {
  ancestors,
  buildTree,
  canMoveInto,
  childrenOf,
  dropTarget,
  dropZone,
  keyboardTarget,
  moveDestinations,
  subtreeIds,
  visibleRows,
} from './treeModel';

const association: ProjectAssociation = {
  mode: 'inherit',
  projectId: null,
  projectName: null,
  projectArchived: false,
  effective: {
    projectId: null,
    projectName: null,
    source: 'none',
    sourceFolderId: null,
    sourceFolderName: null,
  },
};

const common = (id: string, position: number) => ({
  id,
  position,
  version: '1',
  createdUtc: '2026-01-01T00:00:00Z',
  updatedUtc: '2026-01-01T00:00:00Z',
  projectAssociation: association,
});

const folder = (
  id: string,
  parentFolderId: string | null,
  position: number,
): NoteFolder => ({ ...common(id, position), parentFolderId, name: id });

const note = (
  id: string,
  folderId: string | null,
  position: number,
): NoteSummary => ({ ...common(id, position), folderId, title: id });

/*
 * reading
 * work/
 *   retro
 *   web/
 *     design/
 *   meeting
 * ideas
 */
const model = buildTree({
  folders: [
    folder('work', null, 1),
    folder('web', 'work', 1),
    folder('design', 'web', 0),
  ],
  notes: [
    note('ideas', null, 2),
    note('reading', null, 0),
    note('meeting', 'work', 2),
    note('retro', 'work', 0),
  ],
});

const names = (ids: readonly { item: { id: string } }[]) =>
  ids.map((row) => row.item.id);

describe('tree model', () => {
  it('mixes folders and notes in their own order, folders first only on a tie', () => {
    expect(childrenOf(model, null).map((item) => item.id)).toEqual([
      'reading',
      'work',
      'ideas',
    ]);
    const tied = buildTree({
      folders: [folder('z-folder', null, 0)],
      notes: [note('a-note', null, 0)],
    });
    expect(childrenOf(tied, null).map((item) => item.id)).toEqual([
      'z-folder',
      'a-note',
    ]);
  });

  it('shows the rows of the open folders only', () => {
    expect(names(visibleRows(model, new Set()))).toEqual([
      'reading',
      'work',
      'ideas',
    ]);
    const rows = visibleRows(model, new Set(['work', 'web']));
    expect(names(rows)).toEqual([
      'reading',
      'work',
      'retro',
      'web',
      'design',
      'meeting',
      'ideas',
    ]);
    expect(rows.map((row) => row.depth)).toEqual([0, 0, 1, 1, 2, 1, 0]);
    expect(rows[3]).toMatchObject({ setSize: 3, posInSet: 2, expanded: true });
  });

  it('shows only the matches and their folders, open, when filtered', () => {
    const rows = visibleRows(model, new Set(), new Set(['work', 'meeting']));
    expect(names(rows)).toEqual(['work', 'meeting']);
  });

  it('never lets a folder go into itself or a folder inside it', () => {
    expect(canMoveInto(model, 'work', 'work')).toBe(false);
    expect(canMoveInto(model, 'work', 'design')).toBe(false);
    expect(canMoveInto(model, 'design', 'work')).toBe(true);
    expect(canMoveInto(model, 'work', null)).toBe(true);
    expect(canMoveInto(model, 'reading', 'ideas')).toBe(false);
    expect(dropTarget(model, 'work', 'design', 'inside')).toBeNull();
    expect(dropTarget(model, 'work', 'design', 'before')).toBeNull();
    expect(dropTarget(model, 'work', 'work', 'inside')).toBeNull();
    expect(moveDestinations(model, 'work')).toEqual([]);
    expect(moveDestinations(model, 'reading').map((d) => d.item.id)).toEqual([
      'work',
      'web',
      'design',
    ]);
  });

  it('turns a drop into a parent and a place among the other items', () => {
    expect(dropTarget(model, 'ideas', 'work', 'inside')).toEqual({
      parentId: 'work',
      position: null,
    });
    expect(dropTarget(model, 'ideas', 'reading', 'before')).toEqual({
      parentId: null,
      position: 0,
    });
    // The dragged item does not count among its new siblings.
    expect(dropTarget(model, 'reading', 'work', 'after')).toEqual({
      parentId: null,
      position: 1,
    });
    expect(dropTarget(model, 'ideas', 'reading', 'inside')).toBeNull();
    expect(dropZone('folder', 2, 40)).toBe('before');
    expect(dropZone('folder', 20, 40)).toBe('inside');
    expect(dropZone('folder', 38, 40)).toBe('after');
    expect(dropZone('note', 19, 40)).toBe('before');
    expect(dropZone('note', 21, 40)).toBe('after');
  });

  it('moves by keyboard as dragging would', () => {
    expect(keyboardTarget(model, 'work', 'up')).toEqual({
      parentId: null,
      position: 0,
    });
    expect(keyboardTarget(model, 'reading', 'up')).toBeNull();
    expect(keyboardTarget(model, 'ideas', 'down')).toBeNull();
    expect(keyboardTarget(model, 'meeting', 'in')).toEqual({
      parentId: 'web',
      position: null,
    });
    expect(keyboardTarget(model, 'retro', 'in')).toBeNull();
    // Out of a folder, to just after it.
    expect(keyboardTarget(model, 'retro', 'out')).toEqual({
      parentId: null,
      position: 2,
    });
    expect(keyboardTarget(model, 'reading', 'out')).toBeNull();
  });

  it('walks a very deep tree without running out of stack', () => {
    const deep = buildTree({
      folders: Array.from({ length: 20_000 }, (_, index) =>
        folder(`f${index}`, index ? `f${index - 1}` : null, 0),
      ),
      notes: [],
    });
    const all = new Set(deep.byId.keys());

    expect(visibleRows(deep, all)).toHaveLength(20_000);
    expect(subtreeIds(deep, 'f0')).toHaveLength(20_000);
    expect(ancestors(deep, 'f19999')).toHaveLength(19_999);
  });
});
