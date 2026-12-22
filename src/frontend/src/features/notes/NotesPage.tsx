import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react';
import { useNavigate, useParams } from 'react-router';
import { ApiError } from '../../shared/api/http';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { Icon } from '../../shared/ui/Icon';
import { LoadingState } from '../../shared/ui/LoadingState';
import { useAuth } from '../auth/authContext';
import {
  createFolder,
  createNote,
  deleteFolder,
  deleteNote,
  getNote,
  moveFolder,
  moveNote,
  saveNote,
  searchLimit,
  updateFolder,
  type AssociationInput,
  type NoteTree as Tree,
} from './api';
import { ContextMenu, type MenuItem } from './ContextMenu';
import {
  AssociationDialog,
  DeleteFolderDialog,
  DeleteNoteDialog,
  MoveDialog,
} from './dialogs';
import { NotePane } from './NotePane';
import { NoteTabs } from './NoteTabs';
import { NoteTree } from './NoteTree';
import { activate, storeFor, type SessionStore } from './sessionStore';
import { loadWorkspace, saveWorkspace, type Workspace } from './storage';
import {
  ancestors,
  buildTree,
  folderPathText,
  subtreeIds,
  visibleRows,
  type MoveTarget,
  type TreeModel,
} from './treeModel';
import { useNoteSearch } from './useNoteSearch';
import { useNoteTree } from './useNoteTree';
import './Notes.css';

/** The most notes that are open at once. Opening one more closes the one unused the longest. */
export const maxTabs = 12;
const newNoteTitle = 'Untitled note';

type Dialog = { kind: 'move' | 'association' | 'delete'; id: string } | null;

const describe = (error: unknown) =>
  error instanceof Error ? error.message : 'Something went wrong.';

const openTab = (workspace: Workspace, id: string): Workspace => ({
  ...workspace,
  tabs: workspace.tabs.includes(id) ? workspace.tabs : [...workspace.tabs, id],
  active: id,
});

const expandIn = (workspace: Workspace, ids: string[]): Workspace =>
  ids.every((id) => workspace.expanded.includes(id))
    ? workspace
    : { ...workspace, expanded: [...new Set([...workspace.expanded, ...ids])] };

/** The tree with the titles of open notes as they are being typed. */
function withOpenTitles(tree: Tree, store: SessionStore): Tree {
  return {
    ...tree,
    notes: tree.notes.map((note) => {
      const title = store.get(note.id)?.getState().title.trim();
      return title && title !== note.title ? { ...note, title } : note;
    }),
  };
}

export function NotesPage() {
  const { state } = useAuth();
  if (state.status !== 'authenticated') return null;
  return <NotesWorkspace key={state.user.id} accountId={state.user.id} />;
}

/** The two panels: the tree of folders and notes, and the open notes. */
function NotesWorkspace({ accountId }: { accountId: string }) {
  const { noteId } = useParams();
  const navigate = useNavigate();
  const store = storeFor(accountId);
  const sessions = useSyncExternalStore(store.subscribe, store.getSessions);
  const { tree, error: treeError, reload } = useNoteTree();

  const [workspace, setWorkspace] = useState(() => loadWorkspace(accountId));
  const [seenNote, setSeenNote] = useState<string>();
  const [revealed, setRevealed] = useState<string | null>(null);
  const [pruned, setPruned] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [newFolder, setNewFolder] = useState<{
    parentId: string | null;
  } | null>(null);
  const [menu, setMenu] = useState<{
    id: string;
    x: number;
    y: number;
  } | null>(null);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [newMenu, setNewMenu] = useState<{ x: number; y: number } | null>(null);
  // What a change did is already on the page, so it is only spoken. A problem is shown as well.
  const [message, setMessage] = useState({ text: '', problem: false });
  const announce = (text: string) => setMessage({ text, problem: false });
  const report = (text: string) => setMessage({ text, problem: true });
  const [searchText, setSearchText] = useState('');
  const [focusRequest, setFocusRequest] = useState<{
    id: string;
    nonce: number;
  } | null>(null);
  const [focusTitle, setFocusTitle] = useState<string | null>(null);
  const [drawer, setDrawer] = useState(false);
  const searchField = useRef<HTMLInputElement>(null);
  const drawerButton = useRef<HTMLButtonElement>(null);
  const newButton = useRef<HTMLButtonElement>(null);
  const recent = useRef<string[]>([]);
  const moving = useRef(false);
  const nonce = useRef(0);

  const model = useMemo(
    () => (tree ? buildTree(withOpenTitles(tree, store)) : null),
    // `sessions` changes when an open note's title does.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [tree, store, sessions],
  );

  // Choosing a note opens its tab. Compared during rendering, so that closing the tab of the address does not reopen it.
  if (noteId !== seenNote) {
    setSeenNote(noteId);
    if (noteId) {
      setWorkspace((current) => openTab(current, noteId));
      setSelectedId(noteId);
    }
  }
  // The folders above the note on screen are opened, once the tree is known.
  const reveal = noteId && model?.byId.has(noteId) ? noteId : null;
  if (reveal !== revealed) {
    setRevealed(reveal);
    if (reveal && model) {
      const above = ancestors(model, reveal).map((folder) => folder.id);
      setWorkspace((current) => expandIn(current, above));
    }
  }
  // Tabs kept from before may belong to notes that have since been deleted. They go without a fuss, unless they
  // hold text that was never saved.
  if (!pruned && tree) {
    setPruned(true);
    const known = new Set(tree.notes.map((note) => note.id));
    setWorkspace((current) => {
      const tabs = current.tabs.filter(
        (id) => known.has(id) || id === noteId || store.get(id)?.isDirty(),
      );
      return {
        ...current,
        tabs,
        active: tabs.includes(current.active ?? '') ? current.active : null,
      };
    });
  }
  // The sessions of the tabs that went are let go.
  useEffect(() => {
    for (const session of store.getSessions()) {
      if (
        pruned &&
        !session.isDirty() &&
        !workspace.tabs.includes(session.noteId)
      ) {
        store.close(session.noteId);
      }
    }
  }, [pruned, store, workspace.tabs]);

  useEffect(() => {
    saveWorkspace(accountId, workspace);
  }, [accountId, workspace]);

  useEffect(() => {
    activate(accountId);
    return () => {
      // Leaving Notes saves what is unsaved. The open notes are kept, and go on retrying if that fails.
      store.keepDrafts();
      void store.flushAll();
    };
  }, [accountId, store]);

  // The address without a note shows the one that was last on screen.
  const restore = useRef(workspace.active);
  useEffect(() => {
    restore.current = workspace.active;
  });
  useEffect(() => {
    if (!noteId && restore.current) {
      void navigate(`/notes/${restore.current}`, { replace: true });
    }
  }, [noteId, navigate]);

  useEffect(
    () =>
      store.onSaved((treeChanged) => {
        if (treeChanged) void reload();
      }),
    [store, reload],
  );

  // Switching notes saves the one that is left, and checks the one that is shown for changes made elsewhere.
  useEffect(() => {
    if (!noteId) return;
    recent.current = [...recent.current.filter((id) => id !== noteId), noteId];
    return () => void store.get(noteId)?.flush();
  }, [noteId, store]);

  useEffect(() => {
    if (!tree) return;
    for (const session of store.getSessions()) {
      const note = tree.notes.find((item) => item.id === session.noteId);
      if (!note) void session.verify();
      // A note that is not on screen is read only when the tree names it differently, so that its tab does too.
      else if (note.id === noteId || note.title !== session.getState().title) {
        void session.refresh(note.version);
      }
    }
  }, [tree, noteId, store]);

  // On a narrow screen the tree covers the note, and Escape puts it away.
  useEffect(() => {
    if (!drawer) return;
    const close = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !event.defaultPrevented) {
        setDrawer(false);
        drawerButton.current?.focus();
      }
    };
    document.addEventListener('keydown', close);
    return () => document.removeEventListener('keydown', close);
  }, [drawer]);

  const flushAll = useCallback(() => store.flushAll(), [store]);
  const search = useNoteSearch(searchText, flushAll);

  const expanded = useMemo(
    () => new Set(workspace.expanded),
    [workspace.expanded],
  );
  const results = search.results;
  const shown = useMemo(() => {
    if (!model || !results) return undefined;
    const ids = new Set<string>();
    for (const id of results.hits.keys()) {
      if (!model.byId.has(id)) continue;
      ids.add(id);
      for (const folder of ancestors(model, id)) ids.add(folder.id);
    }
    return ids;
  }, [model, results]);
  const rows = model ? visibleRows(model, expanded, shown) : [];

  // A result that the tree does not have was written elsewhere since the tree was read.
  const unknownHit =
    results && tree
      ? [...results.hits.keys()].find(
          (id) => !tree.notes.some((note) => note.id === id),
        )
      : undefined;
  useEffect(() => {
    if (unknownHit) void reload();
  }, [unknownHit, reload]);

  const requestFocus = useCallback((id: string) => {
    nonce.current += 1;
    setFocusRequest({ id, nonce: nonce.current });
  }, []);

  const expand = (ids: string[]) =>
    setWorkspace((current) => expandIn(current, ids));

  function toggle(id: string) {
    setWorkspace((current) => ({
      ...current,
      expanded: current.expanded.includes(id)
        ? current.expanded.filter((item) => item !== id)
        : [...current.expanded, id],
    }));
  }

  /** Puts the narrow screen's tree away. The focus, which was in it, goes back to the button that opens it. */
  const closeDrawer = useCallback(() => {
    setDrawer(false);
    drawerButton.current?.focus();
  }, []);

  function show(id: string) {
    if (drawer) closeDrawer();
    void navigate(`/notes/${id}`);
  }

  /** Closes tabs whose notes are gone or have been saved. */
  const removeTabs = useCallback(
    (ids: string[], keepUnsaved: boolean) => {
      for (const id of ids) store.close(id, keepUnsaved);
      const remaining = workspace.tabs.filter((tab) => !ids.includes(tab));
      let active = workspace.active;
      if (noteId && ids.includes(noteId)) {
        // The tab before the closed one, or the one after it.
        const at = workspace.tabs.indexOf(noteId);
        active =
          workspace.tabs
            .slice(0, at)
            .reverse()
            .find((tab) => !ids.includes(tab)) ??
          remaining[0] ??
          null;
        setWorkspace((current) => ({
          ...current,
          tabs: current.tabs.filter((tab) => !ids.includes(tab)),
          active,
        }));
        restore.current = active;
        void navigate(active ? `/notes/${active}` : '/notes');
        return;
      }
      setWorkspace((current) => ({
        ...current,
        tabs: current.tabs.filter((tab) => !ids.includes(tab)),
        active:
          current.active && ids.includes(current.active)
            ? null
            : current.active,
      }));
    },
    [store, workspace, noteId, navigate],
  );

  const titleOf = (id: string) =>
    store.get(id)?.getState().title.trim() ||
    model?.byId.get(id)?.name ||
    'Note';

  async function closeTab(id: string) {
    const session = store.get(id);
    const gone = session?.getState().status === 'gone';
    if (session?.isDirty() && !gone && !(await session.flush())) {
      report(
        `“${titleOf(id)}” is not saved, so its tab stays open. See the note for what is wrong.`,
      );
      show(id);
      return;
    }
    removeTabs([id], !gone);
  }

  const overflow = workspace.tabs.length > maxTabs;
  const closeOldest = useRef(() => {});
  useEffect(() => {
    closeOldest.current = () => {
      const others = workspace.tabs.filter((id) => id !== noteId);
      const unused = others.find((id) => !recent.current.includes(id));
      const oldest = unused ?? recent.current.find((id) => others.includes(id));
      if (oldest) void closeTab(oldest);
    };
  });
  useEffect(() => {
    if (overflow) closeOldest.current();
  }, [overflow, workspace.tabs.length]);

  const folderFor = (id: string | null): string | null => {
    const item = id ? model?.byId.get(id) : undefined;
    if (!item) return null;
    return item.kind === 'folder' ? item.id : item.parentId;
  };

  async function newNote(folderId: string | null) {
    announce('');
    setSearchText('');
    try {
      const note = await createNote(newNoteTitle, folderId);
      if (folderId) expand([folderId]);
      await reload();
      store.open(note);
      setFocusTitle(note.id);
      show(note.id);
    } catch (error) {
      report(`The note was not created. ${describe(error)}`);
    }
  }

  function startFolder(parentId: string | null) {
    announce('');
    setSearchText('');
    if (parentId) expand([parentId]);
    setNewFolder({ parentId });
  }

  async function endNewFolder(name: string | null) {
    const parentId = newFolder?.parentId ?? null;
    setNewFolder(null);
    if (!name?.trim()) return;
    try {
      const folder = await createFolder(name, parentId);
      await reload();
      setSelectedId(folder.id);
      requestFocus(folder.id);
    } catch (error) {
      report(`The folder was not created. ${describe(error)}`);
    }
  }

  /** Changes the title or project of a note, through its open session when it has one. */
  async function changeNote(
    id: string,
    change: { title?: string; association?: AssociationInput },
  ) {
    const session = store.get(id);
    if (session) {
      const { draft, status } = session.getState();
      if (draft || status === 'conflict' || status === 'gone') {
        show(id);
        throw new Error("Deal with the note's unsaved changes first.");
      }
      session.edit(change);
      if (!(await session.flush())) {
        throw new Error(
          session.getState().message ?? 'The note could not be saved yet.',
        );
      }
    } else {
      const note = await getNote(id);
      await saveNote(id, {
        title: change.title ?? note.title,
        content: note.content,
        projectAssociation: change.association ?? {
          mode: note.projectAssociation.mode,
          projectId: note.projectAssociation.projectId,
        },
        version: note.version,
      });
    }
    await reload();
  }

  async function endRename(id: string, name: string | null) {
    setRenamingId(null);
    requestFocus(id);
    const item = model?.byId.get(id);
    if (!item || name === null || name.trim() === item.name) return;
    const trimmed = name.trim();
    if (!trimmed) {
      report('A name is required. The previous name is kept.');
      return;
    }
    try {
      if (item.kind === 'folder') {
        await updateFolder(id, {
          name: trimmed,
          projectAssociation: {
            mode: item.association.mode,
            projectId: item.association.projectId,
          },
          version: item.version,
        });
        await reload();
      } else {
        await changeNote(id, { title: trimmed });
      }
      announce(`Renamed to “${trimmed}”.`);
    } catch (error) {
      report(`Not renamed. ${describe(error)}`);
      await reload();
    }
  }

  async function move(id: string, target: MoveTarget) {
    const item = model?.byId.get(id);
    if (!item || moving.current) return;
    moving.current = true;
    try {
      const request = item.kind === 'folder' ? moveFolder : moveNote;
      const result = await request(id, target.parentId, target.position);
      if (target.parentId) expand([target.parentId]);
      await reload();
      const into =
        target.parentId === item.parentId
          ? ''
          : target.parentId
            ? ` into “${model?.byId.get(target.parentId)?.name}”`
            : ' to the top level';
      const changed = result.effectiveChangedCount;
      announce(
        `Moved “${item.name}”${into}.${changed ? ` ${changed === 1 ? '1 item now has' : `${changed} items now have`} a different project.` : ''}`,
      );
      setSelectedId(id);
      requestFocus(id);
    } catch (error) {
      report(
        `Not moved. ${error instanceof ApiError ? (Object.values(error.fieldErrors)[0]?.[0] ?? error.message) : describe(error)}`,
      );
      await reload();
    } finally {
      moving.current = false;
    }
  }

  async function associate(id: string, association: AssociationInput) {
    const item = model!.byId.get(id)!;
    if (item.kind === 'note') {
      await changeNote(id, { association });
      announce('Project saved.');
      return;
    }
    await updateFolder(id, {
      name: item.name,
      projectAssociation: association,
      version: item.version,
    });
    const next = await reload();
    let changed = 0;
    if (next) {
      const after = buildTree(next);
      changed = subtreeIds(model!, id).filter(
        (entry) =>
          entry !== id &&
          model!.byId.get(entry)?.association.effective.projectId !==
            after.byId.get(entry)?.association.effective.projectId,
      ).length;
    }
    announce(
      `Project saved.${changed ? ` ${changed === 1 ? '1 item inside now has' : `${changed} items inside now have`} a different project.` : ''}`,
    );
  }

  async function removeNote(id: string) {
    const session = store.get(id);
    // No save runs while the note is being deleted. If it is not deleted, the note and its tab stay as they were.
    session?.suspend();
    try {
      await deleteNote(id);
    } catch (error) {
      if (!(error instanceof ApiError && error.status === 404)) {
        session?.resume();
        throw error;
      }
    }
    const name = titleOf(id);
    setDialog(null);
    removeTabs([id], false);
    await reload();
    announce(`Deleted “${name}”.`);
  }

  const noteIdsIn = (folderId: string) =>
    model
      ? subtreeIds(model, folderId).filter(
          (id) => model.byId.get(id)?.kind === 'note',
        )
      : [];

  async function removeFolder(id: string) {
    const name = model?.byId.get(id)?.name;
    const inside = noteIdsIn(id);
    for (const note of inside) store.get(note)?.suspend();
    try {
      await deleteFolder(id);
    } catch (error) {
      if (!(error instanceof ApiError && error.status === 404)) {
        for (const note of inside) store.get(note)?.resume();
        throw error;
      }
    }
    setDialog(null);
    removeTabs(inside, false);
    setSelectedId(null);
    await reload();
    announce(`Deleted “${name}” and everything in it.`);
  }

  function menuItems(tree: TreeModel, id: string): (MenuItem | 'separator')[] {
    const item = tree.byId.get(id)!;
    const shared: (MenuItem | 'separator')[] = [
      {
        label: 'Rename',
        action: () => {
          setSearchText('');
          setRenamingId(id);
        },
      },
      {
        label: 'Associate with project…',
        action: () => setDialog({ kind: 'association', id }),
      },
      { label: 'Move to…', action: () => setDialog({ kind: 'move', id }) },
      'separator',
      {
        label: item.kind === 'folder' ? 'Delete folder…' : 'Delete note…',
        action: () => setDialog({ kind: 'delete', id }),
        danger: true,
      },
    ];
    return item.kind === 'folder'
      ? [
          { label: 'New note here', action: () => void newNote(id) },
          { label: 'New subfolder', action: () => startFolder(id) },
          ...shared,
        ]
      : [{ label: 'Open', action: () => show(id) }, ...shared];
  }

  const dialogItem = dialog ? model?.byId.get(dialog.id) : undefined;
  const closeDialog = () => {
    const id = dialog?.id;
    setDialog(null);
    if (id) requestFocus(id);
  };
  const activeSession = noteId ? store.get(noteId) : undefined;
  const empty = model !== null && model.byId.size === 0 && !newFolder;

  return (
    <>
      <title>{`${noteId ? `${titleOf(noteId)} · ` : ''}Notes · NEXUS`}</title>
      <h1 className="visually-hidden">Notes</h1>
      <div className="notes">
        <Button
          ref={drawerButton}
          variant="quiet"
          className="notes-drawer-button"
          aria-expanded={drawer}
          aria-controls="notes-tree-panel"
          onClick={() => setDrawer(!drawer)}
        >
          <Icon name="folder" />
          Browse notes
        </Button>
        <section
          id="notes-tree-panel"
          className={drawer ? 'notes-tree notes-tree--open' : 'notes-tree'}
          aria-label="Folders and notes panel"
        >
          <div className="notes-search" role="search">
            <input
              ref={searchField}
              type="search"
              className="control"
              aria-label="Search notes"
              placeholder="Search notes"
              value={searchText}
              maxLength={100}
              onChange={(event) => setSearchText(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === 'Escape' && searchText) {
                  event.preventDefault();
                  event.stopPropagation();
                  setSearchText('');
                }
                if (event.key === 'ArrowDown' && rows.length > 0) {
                  event.preventDefault();
                  const first =
                    rows.find((row) => row.item.kind === 'note' && results) ??
                    rows[0]!;
                  setSelectedId(first.item.id);
                  requestFocus(first.item.id);
                }
              }}
            />
            {searchText && (
              <Button
                variant="quiet"
                onClick={() => {
                  setSearchText('');
                  searchField.current?.focus();
                }}
              >
                Clear
              </Button>
            )}
            <Button
              ref={newButton}
              className="notes-new"
              aria-label="New note or folder"
              title="New note or folder"
              aria-haspopup="menu"
              aria-expanded={newMenu !== null}
              onClick={(event) => {
                const box = event.currentTarget.getBoundingClientRect();
                setNewMenu({ x: box.left, y: box.bottom + 4 });
              }}
            >
              <Icon name="plus" />
            </Button>
          </div>
          <p className="notes-search-status" role="status">
            {!search.query
              ? ''
              : search.error
                ? `The search failed. ${search.error}`
                : search.searching || !results
                  ? 'Searching…'
                  : results.total === 0
                    ? `No notes match “${results.query}”.`
                    : results.total > searchLimit
                      ? `Showing the first ${searchLimit} matches. Refine the search to see fewer.`
                      : `${results.total} ${results.total === 1 ? 'note matches' : 'notes match'} “${results.query}”.`}
          </p>
          {/* A click on the empty space below the tree clears the selection, so that new items go to the top level. */}
          {/* eslint-disable-next-line jsx-a11y-x/click-events-have-key-events, jsx-a11y-x/no-static-element-interactions */}
          <div
            className="notes-tree-scroll"
            onClick={(event) => {
              if (event.target === event.currentTarget) setSelectedId(null);
            }}
          >
            {treeError && (
              <FormAlert>
                <p>{treeError}</p>
                <Button variant="quiet" onClick={() => void reload()}>
                  Retry
                </Button>
              </FormAlert>
            )}
            {!model && !treeError && <LoadingState label="Loading notes…" />}
            {empty && (
              <EmptyState title="No notes yet" icon="notes">
                Use the + button to create a note, or a folder to keep notes in.
              </EmptyState>
            )}
            {model && !empty && (
              <NoteTree
                model={model}
                rows={rows}
                activeId={noteId ?? null}
                selectedId={selectedId}
                renamingId={renamingId}
                newFolder={newFolder}
                search={results}
                focusRequest={focusRequest}
                onSelect={setSelectedId}
                onToggle={toggle}
                onOpen={show}
                onRenameStart={(id) => {
                  if (!results) setRenamingId(id);
                }}
                onRenameEnd={(id, name) => void endRename(id, name)}
                onNewFolderEnd={(name) => void endNewFolder(name)}
                onDelete={(id) => setDialog({ kind: 'delete', id })}
                onMove={(id, target) => void move(id, target)}
                onMoveDialog={(id) => setDialog({ kind: 'move', id })}
                onMenu={(id, x, y) => {
                  setSelectedId(id);
                  setMenu({ id, x, y });
                }}
                onLeaveTop={() => searchField.current?.focus()}
                onEscape={() => {
                  if (searchText) {
                    setSearchText('');
                    searchField.current?.focus();
                  } else {
                    setSelectedId(null);
                  }
                }}
              />
            )}
          </div>
        </section>

        <section className="notes-main" aria-label="Note editor">
          {workspace.tabs.length > 0 && (
            <NoteTabs
              tabs={workspace.tabs.map((id) => ({
                id,
                title: titleOf(id),
                location: model ? folderPathText(model, id) : '',
                unsaved: store.get(id)?.isDirty() ?? false,
              }))}
              activeId={noteId ?? null}
              onSelect={show}
              onClose={(id) => void closeTab(id)}
            />
          )}
          <p
            className={message.problem ? 'notes-message' : 'visually-hidden'}
            role="status"
          >
            {message.text}
          </p>
          {workspace.tabs.map((id) => {
            const session = store.get(id);
            if (!session) return null;
            return (
              <div key={id} className="note-pane" hidden={id !== noteId}>
                <NotePane
                  session={session}
                  association={model?.byId.get(id)?.association ?? null}
                  focusTitle={focusTitle === id && id === noteId}
                  onTitleFocused={() => setFocusTitle(null)}
                  onProperties={() => setDialog({ kind: 'association', id })}
                  onClose={() => void closeTab(id)}
                />
              </div>
            );
          })}
          {noteId && !activeSession && (
            <NoteLoader
              key={noteId}
              id={noteId}
              store={store}
              onClose={() => removeTabs([noteId], true)}
            />
          )}
          {!noteId && (
            <div className="notes-none">
              <p>Open a note from the tree, or create one.</p>
            </div>
          )}
        </section>
      </div>

      {newMenu && (
        <ContextMenu
          label="New note or folder"
          x={newMenu.x}
          y={newMenu.y}
          items={[
            {
              label: 'New note',
              action: () => void newNote(folderFor(selectedId)),
            },
            {
              label: 'New folder',
              action: () => startFolder(folderFor(selectedId)),
            },
          ]}
          onClose={(restoreFocus) => {
            setNewMenu(null);
            if (restoreFocus) newButton.current?.focus();
          }}
        />
      )}
      {menu && model?.byId.has(menu.id) && (
        <ContextMenu
          label={`Actions for ${model.byId.get(menu.id)!.name}`}
          x={menu.x}
          y={menu.y}
          items={menuItems(model, menu.id)}
          onClose={(restoreFocus) => {
            setMenu(null);
            if (restoreFocus) requestFocus(menu.id);
          }}
        />
      )}
      {dialog?.kind === 'move' && dialogItem && (
        <MoveDialog
          model={model!}
          item={dialogItem}
          onClose={closeDialog}
          onMove={(parentId) => {
            setDialog(null);
            if (parentId !== dialogItem.parentId) {
              void move(dialogItem.id, { parentId, position: null });
            } else {
              requestFocus(dialogItem.id);
            }
          }}
        />
      )}
      {dialog?.kind === 'association' && dialogItem && (
        <AssociationDialog
          model={model!}
          item={dialogItem}
          onClose={() => setDialog(null)}
          onSave={(association) => associate(dialogItem.id, association)}
        />
      )}
      {dialog?.kind === 'delete' && dialogItem?.kind === 'note' && (
        <DeleteNoteDialog
          item={dialogItem}
          onClose={closeDialog}
          onConfirm={() => removeNote(dialogItem.id)}
        />
      )}
      {dialog?.kind === 'delete' && dialogItem?.kind === 'folder' && (
        <DeleteFolderDialog
          item={dialogItem}
          openTabs={
            noteIdsIn(dialogItem.id).filter((id) => workspace.tabs.includes(id))
              .length
          }
          unsavedTabs={
            noteIdsIn(dialogItem.id).filter((id) => store.get(id)?.isDirty())
              .length
          }
          onClose={closeDialog}
          onConfirm={() => removeFolder(dialogItem.id)}
        />
      )}
    </>
  );
}

/** Reads the note that is to be shown, the first time it is. */
function NoteLoader({
  id,
  store,
  onClose,
}: {
  id: string;
  store: SessionStore;
  onClose: () => void;
}) {
  const [failure, setFailure] = useState<{
    gone: boolean;
    message: string;
  } | null>(null);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    getNote(id, controller.signal).then(
      (note) => {
        if (!controller.signal.aborted) store.open(note);
      },
      (error: unknown) => {
        if (controller.signal.aborted) return;
        setFailure({
          gone: error instanceof ApiError && error.status === 404,
          message: describe(error),
        });
      },
    );
    return () => controller.abort();
  }, [id, store, attempt]);

  if (!failure) return <LoadingState label="Loading note…" />;
  return (
    <div className="note-panel note-panel--warning" role="alert">
      <p>
        {failure.gone ? (
          <strong>This note no longer exists.</strong>
        ) : (
          failure.message
        )}
      </p>
      <div className="note-panel-actions">
        {failure.gone ? (
          <Button variant="quiet" onClick={onClose}>
            Close tab
          </Button>
        ) : (
          <Button
            variant="quiet"
            onClick={() => {
              setFailure(null);
              setAttempt((current) => current + 1);
            }}
          >
            Retry
          </Button>
        )}
      </div>
    </div>
  );
}
