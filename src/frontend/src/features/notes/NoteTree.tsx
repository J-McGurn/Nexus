import {
  DndContext,
  DragOverlay,
  MouseSensor,
  pointerWithin,
  TouchSensor,
  useDraggable,
  useDroppable,
  useSensor,
  useSensors,
} from '@dnd-kit/core';
import {
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type MouseEvent,
  type ReactNode,
} from 'react';
import { Icon } from '../../shared/ui/Icon';
import type { SearchHit } from './api';
import { associationMarker } from './associationText';
import {
  childrenOf,
  dropTarget,
  dropZone,
  folderPathText,
  keyboardTarget,
  type DropZone,
  type MoveTarget,
  type TreeItem,
  type TreeModel,
  type TreeRow,
} from './treeModel';

/** Beyond this depth rows stop indenting, and say where they are in their tooltip instead. */
const maxIndent = 8;
const rootDropId = 'root';
const folderNameMaxLength = 120;
const noteTitleMaxLength = 200;

export interface TreeSearch {
  query: string;
  hits: ReadonlyMap<string, SearchHit>;
}

export interface NoteTreeHandlers {
  onSelect: (id: string | null) => void;
  onToggle: (id: string) => void;
  onOpen: (id: string) => void;
  onRenameStart: (id: string) => void;
  /** With null, the rename was given up. */
  onRenameEnd: (id: string, name: string | null) => void;
  onNewFolderEnd: (name: string | null) => void;
  onDelete: (id: string) => void;
  onMove: (id: string, target: MoveTarget) => void;
  onMoveDialog: (id: string) => void;
  onMenu: (id: string, x: number, y: number) => void;
  /** The arrow up from the first row. */
  onLeaveTop: () => void;
  onEscape: () => void;
}

interface NoteTreeProps extends NoteTreeHandlers {
  model: TreeModel;
  rows: readonly TreeRow[];
  activeId: string | null;
  selectedId: string | null;
  renamingId: string | null;
  /** A folder that is being named and does not exist yet. */
  newFolder: { parentId: string | null } | null;
  search: TreeSearch | null;
  /** Changes when a row is to take the focus. */
  focusRequest: { id: string; nonce: number } | null;
}

interface Indicator {
  overId: string;
  zone: DropZone;
  allowed: boolean;
}

function Highlighted({ text, query }: { text: string; query: string }) {
  const parts: ReactNode[] = [];
  const lower = text.toLowerCase();
  const needle = query.toLowerCase();
  let from = 0;
  let at = needle ? lower.indexOf(needle) : -1;
  while (at >= 0) {
    parts.push(
      text.slice(from, at),
      <mark key={at}>{text.slice(at, at + needle.length)}</mark>,
    );
    from = at + needle.length;
    at = lower.indexOf(needle, from);
  }
  parts.push(text.slice(from));
  return <>{parts}</>;
}

/** The field that names a folder or renames an item in place. Enter keeps the name, Escape does not. */
function NameInput({
  initial,
  label,
  maxLength,
  onEnd,
}: {
  initial: string;
  label: string;
  maxLength: number;
  onEnd: (name: string | null) => void;
}) {
  const input = useRef<HTMLInputElement>(null);
  const done = useRef(false);
  useEffect(() => {
    input.current?.focus();
    input.current?.select();
  }, []);
  const end = (name: string | null) => {
    if (done.current) return;
    done.current = true;
    onEnd(name);
  };
  return (
    <input
      ref={input}
      className="note-rename"
      aria-label={label}
      defaultValue={initial}
      maxLength={maxLength}
      onClick={(event) => event.stopPropagation()}
      onMouseDown={(event) => event.stopPropagation()}
      onKeyDown={(event) => {
        event.stopPropagation();
        if (event.key === 'Enter') {
          event.preventDefault();
          end(event.currentTarget.value);
        }
        if (event.key === 'Escape') {
          event.preventDefault();
          end(null);
        }
      }}
      onBlur={(event) => end(event.currentTarget.value)}
    />
  );
}

interface RowProps {
  row: TreeRow;
  model: TreeModel;
  tabbable: boolean;
  active: boolean;
  selected: boolean;
  renaming: boolean;
  search: TreeSearch | null;
  indicator: Indicator | null;
  /** Whether any row is being dragged. */
  dragging: boolean;
  register: (id: string, element: HTMLLIElement | null) => void;
  onKeyDown: (event: KeyboardEvent, item: TreeItem) => void;
  onClick: (item: TreeItem) => void;
  onRenameEnd: (id: string, name: string | null) => void;
  onMenu: (id: string, x: number, y: number) => void;
}

function Row({
  row,
  model,
  tabbable,
  active,
  selected,
  renaming,
  search,
  indicator,
  dragging,
  register,
  onKeyDown,
  onClick,
  onRenameEnd,
  onMenu,
}: RowProps) {
  const { item, depth } = row;
  const folder = item.kind === 'folder';
  const still = search !== null || renaming;
  const drag = useDraggable({ id: item.id, disabled: still });
  const drop = useDroppable({ id: item.id, disabled: still });
  const marker = associationMarker(item.association);
  const hit = search?.hits.get(item.id);
  const where = hit
    ? hit.folderPath.map((entry) => entry.name).join(' / ') || 'Top level'
    : null;
  // The name holds everything the row shows, in the order it shows it.
  const label = [
    `${folder ? 'Folder' : 'Note'} ${item.name}`,
    hit && `${where}, ${hit.snippet}`,
    marker && `${marker.text}: ${marker.description}`,
  ]
    .filter(Boolean)
    .join(', ');
  const over = indicator?.overId === item.id ? indicator : null;

  const classes = [
    'note-row',
    active && 'note-row--active',
    selected && 'note-row--selected',
    drag.isDragging && 'note-row--dragging',
    over &&
      (over.allowed ? `note-row--drop-${over.zone}` : 'note-row--blocked'),
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <li
      ref={(element) => {
        drag.setNodeRef(element);
        drop.setNodeRef(element);
        register(item.id, element);
      }}
      role="treeitem"
      className={classes}
      aria-label={label}
      aria-level={depth + 1}
      aria-setsize={row.setSize}
      aria-posinset={row.posInSet}
      aria-expanded={folder ? row.expanded : undefined}
      aria-selected={active}
      tabIndex={tabbable ? 0 : -1}
      title={
        depth > maxIndent
          ? `${folderPathText(model, item.id)} / ${item.name}`
          : undefined
      }
      style={{ paddingLeft: `${Math.min(depth, maxIndent) * 1.1 + 0.25}rem` }}
      {...drag.listeners}
      onKeyDown={(event) => onKeyDown(event, item)}
      onClick={() => onClick(item)}
      onContextMenu={(event: MouseEvent) => {
        event.preventDefault();
        // A held finger starts a drag, and the menu that the browser then asks for is not wanted.
        if (!dragging) onMenu(item.id, event.clientX, event.clientY);
      }}
    >
      <span
        className={
          row.expanded ? 'note-chevron note-chevron--open' : 'note-chevron'
        }
        aria-hidden="true"
      >
        {folder && <Icon name="chevronRight" />}
      </span>
      <Icon name={folder ? 'folder' : 'notes'} />
      <span className="note-row-main">
        {renaming ? (
          <NameInput
            initial={item.name}
            label={folder ? 'Folder name' : 'Note title'}
            maxLength={folder ? folderNameMaxLength : noteTitleMaxLength}
            onEnd={(name) => onRenameEnd(item.id, name)}
          />
        ) : (
          <span className="note-row-name">
            {search && !folder ? (
              <Highlighted text={item.name} query={search.query} />
            ) : (
              item.name
            )}
          </span>
        )}
        {/* The spaces keep the words apart for those that read the row's text, and take up no room. */}{' '}
        {hit && (
          <span className="note-row-caption">
            <span className="note-row-where">{where}</span>{' '}
            {hit.snippet && (
              <span className="note-row-snippet">
                <Highlighted text={hit.snippet} query={search!.query} />
              </span>
            )}
          </span>
        )}
      </span>
      {marker && (
        // Drawn by the stylesheet: the row's name says the same, and in full.
        <span
          className={`note-marker note-marker--${marker.kind}`}
          title={marker.description}
          data-marker={marker.text}
          aria-hidden="true"
        />
      )}
      <button
        type="button"
        className="note-more"
        tabIndex={-1}
        aria-label={`Actions for ${item.name}`}
        onMouseDown={(event) => event.stopPropagation()}
        onClick={(event) => {
          event.stopPropagation();
          const box = event.currentTarget.getBoundingClientRect();
          onMenu(item.id, box.left, box.bottom);
        }}
      >
        <Icon name="more" />
      </button>
    </li>
  );
}

function RootDrop({ over }: { over: boolean }) {
  const { setNodeRef } = useDroppable({ id: rootDropId });
  return (
    <div
      ref={setNodeRef}
      className={
        over ? 'note-root-drop note-root-drop--over' : 'note-root-drop'
      }
      aria-hidden="true"
    >
      Drop here to move to the top level
    </div>
  );
}

/**
 * The folders and notes as one tree, following the ARIA tree pattern: the arrow keys move and open, Enter opens,
 * F2 renames, Delete deletes, Alt with the arrows moves the item, and Ctrl+M asks where to move it. Dragging does the
 * same moves with a pointer.
 */
export function NoteTree(props: NoteTreeProps) {
  const {
    model,
    rows,
    activeId,
    selectedId,
    renamingId,
    newFolder,
    search,
    focusRequest,
  } = props;
  const elements = useRef(new Map<string, HTMLLIElement>());
  const [dragId, setDragId] = useState<string | null>(null);
  const [indicator, setIndicator] = useState<Indicator | null>(null);
  const pointer = useRef(0);
  const nameOf = (id: string | number) =>
    id === rootDropId
      ? 'the top level'
      : (model.byId.get(String(id))?.name ?? 'item');
  const sensors = useSensors(
    // A short distance or delay, so that a click stays a click and a touch can still scroll.
    useSensor(MouseSensor, { activationConstraint: { distance: 6 } }),
    useSensor(TouchSensor, {
      activationConstraint: { delay: 250, tolerance: 6 },
    }),
  );

  useEffect(() => {
    if (!dragId) return;
    const track = (event: PointerEvent | TouchEvent) => {
      pointer.current =
        'touches' in event
          ? (event.touches[0]?.clientY ?? pointer.current)
          : event.clientY;
    };
    window.addEventListener('pointermove', track);
    window.addEventListener('touchmove', track);
    return () => {
      window.removeEventListener('pointermove', track);
      window.removeEventListener('touchmove', track);
    };
  }, [dragId]);

  useEffect(() => {
    if (focusRequest) elements.current.get(focusRequest.id)?.focus();
  }, [focusRequest]);

  const visible = new Set(rows.map((row) => row.item.id));
  const tabbable =
    [selectedId, activeId].find((id) => id !== null && visible.has(id)) ??
    rows[0]?.item.id;

  function focus(id: string | undefined) {
    if (id === undefined) return;
    props.onSelect(id);
    elements.current.get(id)?.focus();
  }

  function onClick(item: TreeItem) {
    props.onSelect(item.id);
    if (item.kind === 'note') props.onOpen(item.id);
    else if (!search) props.onToggle(item.id);
  }

  function onKeyDown(event: KeyboardEvent, item: TreeItem) {
    if (event.target !== event.currentTarget) return;
    const at = rows.findIndex((row) => row.item.id === item.id);
    const row = rows[at]!;
    const handled = () => {
      event.preventDefault();
      event.stopPropagation();
    };

    if (event.altKey && event.key.startsWith('Arrow')) {
      handled();
      if (search) return;
      const move = (
        {
          ArrowUp: 'up',
          ArrowDown: 'down',
          ArrowLeft: 'out',
          ArrowRight: 'in',
        } as const
      )[event.key as 'ArrowUp'];
      const target = keyboardTarget(model, item.id, move);
      if (target) props.onMove(item.id, target);
      return;
    }
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'm') {
      handled();
      props.onMoveDialog(item.id);
      return;
    }
    switch (event.key) {
      case 'ArrowDown':
        handled();
        focus(rows[at + 1]?.item.id);
        break;
      case 'ArrowUp':
        handled();
        if (at === 0) props.onLeaveTop();
        else focus(rows[at - 1]?.item.id);
        break;
      case 'Home':
        handled();
        focus(rows[0]?.item.id);
        break;
      case 'End':
        handled();
        focus(rows[rows.length - 1]?.item.id);
        break;
      case 'ArrowRight':
        handled();
        if (item.kind !== 'folder') break;
        if (!row.expanded) props.onToggle(item.id);
        else if (childrenOf(model, item.id).length > 0) {
          focus(rows[at + 1]?.item.id);
        }
        break;
      case 'ArrowLeft':
        handled();
        if (row.expanded && !search) props.onToggle(item.id);
        else if (item.parentId) focus(item.parentId);
        break;
      case 'Enter':
        handled();
        onClick(item);
        break;
      case 'F2':
        handled();
        props.onRenameStart(item.id);
        break;
      case 'Delete':
        handled();
        props.onDelete(item.id);
        break;
      case 'Escape':
        handled();
        props.onEscape();
        break;
      case 'F10':
      case 'ContextMenu': {
        if (event.key === 'F10' && !event.shiftKey) break;
        handled();
        const box = event.currentTarget.getBoundingClientRect();
        props.onMenu(item.id, box.left + 24, box.bottom);
        break;
      }
    }
  }

  // The new folder is named where it will appear: after everything already inside its parent.
  let newFolderAt = -1;
  let newFolderDepth = 0;
  if (newFolder) {
    const parent = rows.findIndex((row) => row.item.id === newFolder.parentId);
    if (parent < 0) newFolderAt = rows.length;
    else {
      newFolderDepth = rows[parent]!.depth + 1;
      newFolderAt = parent + 1;
      while (
        newFolderAt < rows.length &&
        rows[newFolderAt]!.depth >= newFolderDepth
      ) {
        newFolderAt += 1;
      }
    }
  }
  const namingRow = newFolder && (
    <li
      key="new-folder"
      role="treeitem"
      aria-selected="false"
      aria-label="New folder"
      aria-level={newFolderDepth + 1}
      className="note-row"
      style={{
        paddingLeft: `${Math.min(newFolderDepth, maxIndent) * 1.1 + 0.25}rem`,
      }}
    >
      <span className="note-chevron" aria-hidden="true" />
      <Icon name="folder" />
      <span className="note-row-main">
        <NameInput
          initial=""
          label="Folder name"
          maxLength={folderNameMaxLength}
          onEnd={props.onNewFolderEnd}
        />
      </span>
    </li>
  );

  const items: ReactNode[] = rows.map((row) => (
    <Row
      key={row.item.id}
      row={row}
      model={model}
      tabbable={row.item.id === tabbable}
      active={row.item.id === activeId}
      selected={row.item.id === selectedId}
      renaming={row.item.id === renamingId}
      search={search}
      indicator={indicator}
      dragging={dragId !== null}
      register={(id, element) => {
        if (element) elements.current.set(id, element);
        else elements.current.delete(id);
      }}
      onKeyDown={onKeyDown}
      onClick={onClick}
      onRenameEnd={props.onRenameEnd}
      onMenu={props.onMenu}
    />
  ));
  if (namingRow) items.splice(newFolderAt, 0, namingRow);

  function endDrag() {
    setDragId(null);
    setIndicator(null);
  }

  return (
    <DndContext
      sensors={sensors}
      collisionDetection={pointerWithin}
      // What is read out during a drag, by name.
      accessibility={{
        announcements: {
          onDragStart: ({ active }) => `Picked up ${nameOf(active.id)}.`,
          onDragOver: ({ over }) =>
            over ? `Over ${nameOf(over.id)}.` : undefined,
          onDragEnd: () => undefined,
          onDragCancel: ({ active }) => `${nameOf(active.id)} was not moved.`,
        },
      }}
      onDragStart={({ active, activatorEvent }) => {
        const start = activatorEvent as Partial<globalThis.MouseEvent> &
          Partial<TouchEvent>;
        pointer.current = start.touches?.[0]?.clientY ?? start.clientY ?? 0;
        setDragId(String(active.id));
      }}
      onDragMove={({ over }) => {
        if (!dragId || !over) {
          setIndicator(null);
          return;
        }
        const overId = String(over.id);
        if (overId === rootDropId) {
          setIndicator({ overId, zone: 'inside', allowed: true });
          return;
        }
        const item = model.byId.get(overId);
        const box = elements.current.get(overId)?.getBoundingClientRect();
        if (!item || !box || overId === dragId) {
          setIndicator(null);
          return;
        }
        const zone = dropZone(item.kind, pointer.current - box.top, box.height);
        setIndicator({
          overId,
          zone,
          allowed: dropTarget(model, dragId, overId, zone) !== null,
        });
      }}
      onDragCancel={endDrag}
      onDragEnd={() => {
        const target = !indicator?.allowed
          ? null
          : indicator.overId === rootDropId
            ? { parentId: null, position: null }
            : dropTarget(model, dragId!, indicator.overId, indicator.zone);
        if (dragId && target) props.onMove(dragId, target);
        endDrag();
      }}
    >
      {items.length > 0 && (
        <ul role="tree" aria-label="Folders and notes" className="note-tree">
          {items}
        </ul>
      )}
      {dragId && <RootDrop over={indicator?.overId === rootDropId} />}
      <DragOverlay dropAnimation={null}>
        {dragId && (
          <div className="note-drag">{model.byId.get(dragId)?.name}</div>
        )}
      </DragOverlay>
    </DndContext>
  );
}
