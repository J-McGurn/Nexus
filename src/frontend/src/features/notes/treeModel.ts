import type { NoteTree, ProjectAssociation } from './api';

/*
 * The tree as pure data: ordering, visibility, and where a move would put something. Every walk is a loop, because
 * folders nest to any depth.
 */

export type ItemKind = 'folder' | 'note';

export interface TreeItem {
  kind: ItemKind;
  id: string;
  parentId: string | null;
  name: string;
  position: number;
  version: string;
  association: ProjectAssociation;
}

export interface TreeModel {
  byId: ReadonlyMap<string, TreeItem>;
  children: ReadonlyMap<string | null, readonly TreeItem[]>;
}

export interface TreeRow {
  item: TreeItem;
  depth: number;
  setSize: number;
  posInSet: number;
  expanded: boolean;
}

/** Where a move puts an item: a parent, and the place among that parent's other items. Null is the end. */
export interface MoveTarget {
  parentId: string | null;
  position: number | null;
}

export type DropZone = 'before' | 'inside' | 'after';

/** The order of items that share a parent: position, then folders before notes, then identifier. As the server's. */
function compare(a: TreeItem, b: TreeItem): number {
  if (a.position !== b.position) return a.position - b.position;
  if (a.kind !== b.kind) return a.kind === 'folder' ? -1 : 1;
  return a.id < b.id ? -1 : a.id > b.id ? 1 : 0;
}

export function buildTree(tree: NoteTree): TreeModel {
  const items: TreeItem[] = [
    ...tree.folders.map((folder) => ({
      kind: 'folder' as const,
      id: folder.id,
      parentId: folder.parentFolderId,
      name: folder.name,
      position: folder.position,
      version: folder.version,
      association: folder.projectAssociation,
    })),
    ...tree.notes.map((note) => ({
      kind: 'note' as const,
      id: note.id,
      parentId: note.folderId,
      name: note.title,
      position: note.position,
      version: note.version,
      association: note.projectAssociation,
    })),
  ];
  const byId = new Map(items.map((item) => [item.id, item]));
  const children = new Map<string | null, TreeItem[]>();
  for (const item of items) {
    const siblings = children.get(item.parentId);
    if (siblings) siblings.push(item);
    else children.set(item.parentId, [item]);
  }
  for (const siblings of children.values()) siblings.sort(compare);
  return { byId, children };
}

export function childrenOf(
  model: TreeModel,
  parentId: string | null,
): readonly TreeItem[] {
  return model.children.get(parentId) ?? [];
}

/** The folders above an item, from the root down. */
export function ancestors(model: TreeModel, id: string): TreeItem[] {
  const result: TreeItem[] = [];
  const seen = new Set<string>();
  let parent = model.byId.get(id)?.parentId ?? null;
  while (parent !== null && !seen.has(parent)) {
    seen.add(parent);
    const item = model.byId.get(parent);
    if (!item) break;
    result.push(item);
    parent = item.parentId;
  }
  return result.reverse();
}

export function folderPathText(model: TreeModel, id: string): string {
  return ancestors(model, id)
    .map((folder) => folder.name)
    .join(' / ');
}

/**
 * The rows on screen, in order. With `only`, the rows of those items, with every folder among them open: this is how
 * search results are shown, without touching what the user had open.
 */
export function visibleRows(
  model: TreeModel,
  expanded: ReadonlySet<string>,
  only?: ReadonlySet<string>,
): TreeRow[] {
  const rows: TreeRow[] = [];
  const stack: { item: TreeItem; depth: number; size: number; at: number }[] =
    [];
  const push = (parentId: string | null, depth: number) => {
    const siblings = childrenOf(model, parentId).filter(
      (item) => !only || only.has(item.id),
    );
    for (let index = siblings.length - 1; index >= 0; index -= 1) {
      stack.push({
        item: siblings[index]!,
        depth,
        size: siblings.length,
        at: index + 1,
      });
    }
  };
  push(null, 0);
  while (stack.length > 0) {
    const { item, depth, size, at } = stack.pop()!;
    const open =
      item.kind === 'folder' && (only !== undefined || expanded.has(item.id));
    rows.push({ item, depth, setSize: size, posInSet: at, expanded: open });
    if (open) push(item.id, depth + 1);
  }
  return rows;
}

/** An item and everything inside it. */
export function subtreeIds(model: TreeModel, id: string): string[] {
  const result = [id];
  for (let index = 0; index < result.length; index += 1) {
    for (const child of childrenOf(model, result[index]!)) {
      result.push(child.id);
    }
  }
  return result;
}

/** Whether an item may go into a folder: never into itself or into a folder inside it. */
export function canMoveInto(
  model: TreeModel,
  id: string,
  parentId: string | null,
): boolean {
  if (parentId === null) return true;
  if (parentId === id) return false;
  if (model.byId.get(parentId)?.kind !== 'folder') return false;
  return !ancestors(model, parentId).some((folder) => folder.id === id);
}

const withoutSelf = (
  model: TreeModel,
  parentId: string | null,
  id: string,
): TreeItem[] => childrenOf(model, parentId).filter((item) => item.id !== id);

/** Where a drop on a row would put the dragged item, or null when it may not go there. */
export function dropTarget(
  model: TreeModel,
  dragId: string,
  overId: string,
  zone: DropZone,
): MoveTarget | null {
  const over = model.byId.get(overId);
  if (!over || overId === dragId) return null;
  if (zone === 'inside') {
    return over.kind === 'folder' && canMoveInto(model, dragId, over.id)
      ? { parentId: over.id, position: null }
      : null;
  }
  if (!canMoveInto(model, dragId, over.parentId)) return null;
  const siblings = withoutSelf(model, over.parentId, dragId);
  const index = siblings.findIndex((item) => item.id === overId);
  return index < 0
    ? null
    : {
        parentId: over.parentId,
        position: zone === 'before' ? index : index + 1,
      };
}

/** The zone of a row that a pointer is over. A folder also takes a drop into itself, in its middle half. */
export function dropZone(
  kind: ItemKind,
  offset: number,
  height: number,
): DropZone {
  if (kind === 'folder') {
    if (offset < height * 0.25) return 'before';
    return offset > height * 0.75 ? 'after' : 'inside';
  }
  return offset < height / 2 ? 'before' : 'after';
}

export type KeyboardMove = 'up' | 'down' | 'out' | 'in';

/** The keyboard equivalents of dragging: one place up or down, out a level, or into the folder above. */
export function keyboardTarget(
  model: TreeModel,
  id: string,
  move: KeyboardMove,
): MoveTarget | null {
  const item = model.byId.get(id);
  if (!item) return null;
  const siblings = childrenOf(model, item.parentId);
  const index = siblings.findIndex((sibling) => sibling.id === id);
  switch (move) {
    case 'up':
      return index > 0
        ? { parentId: item.parentId, position: index - 1 }
        : null;
    case 'down':
      return index < siblings.length - 1
        ? { parentId: item.parentId, position: index + 1 }
        : null;
    case 'out': {
      if (item.parentId === null) return null;
      const parent = model.byId.get(item.parentId)!;
      const above = withoutSelf(model, parent.parentId, id);
      return {
        parentId: parent.parentId,
        position: above.findIndex((entry) => entry.id === parent.id) + 1,
      };
    }
    case 'in': {
      const previous = siblings[index - 1];
      return previous?.kind === 'folder'
        ? { parentId: previous.id, position: null }
        : null;
    }
  }
}

/** Every folder that an item can be moved into, in tree order, for the "Move to" dialog. */
export function moveDestinations(
  model: TreeModel,
  id: string,
): { item: TreeItem; depth: number }[] {
  const folders = new Set(
    [...model.byId.values()]
      .filter((item) => item.kind === 'folder')
      .map((item) => item.id),
  );
  const excluded = new Set(subtreeIds(model, id));
  for (const folder of excluded) folders.delete(folder);
  return visibleRows(model, folders)
    .filter((row) => folders.has(row.item.id))
    .map(({ item, depth }) => ({ item, depth }));
}
