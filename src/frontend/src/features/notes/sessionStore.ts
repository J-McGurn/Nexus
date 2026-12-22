import { registerSignOutGuard } from '../../shared/signOutGuards';
import type { Note } from './api';
import { NoteSession } from './noteSession';
import { clearWorkspace, removeDraft } from './storage';

/*
 * The open notes of each account, held for as long as the page is. Only the account that is signed in saves: the
 * others are suspended, all of them when a session ends, so that one user's text is never sent with another's session.
 */

const summaryOf = (session: NoteSession) => () => {
  const { title, status } = session.getState();
  return JSON.stringify([title, status, session.isDirty()]);
};

export class SessionStore {
  private readonly sessions = new Map<string, NoteSession>();
  private readonly listeners = new Set<() => void>();
  private readonly savedListeners = new Set<(treeChanged: boolean) => void>();
  private snapshot: readonly NoteSession[] = [];

  readonly accountId: string;

  constructor(accountId: string) {
    this.accountId = accountId;
  }

  getSessions = () => this.snapshot;

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  /** Told after any note is saved. */
  onSaved(listener: (treeChanged: boolean) => void): () => void {
    this.savedListeners.add(listener);
    return () => this.savedListeners.delete(listener);
  }

  get(noteId: string): NoteSession | undefined {
    return this.sessions.get(noteId);
  }

  open(note: Note): NoteSession {
    let session = this.sessions.get(note.id);
    if (!session) {
      session = new NoteSession(this.accountId, note, (treeChanged) => {
        for (const listener of this.savedListeners) listener(treeChanged);
      });
      // The page hears of a change only when what it shows changes, not on every key press in the text.
      const shown = summaryOf(session);
      let last = shown();
      session.subscribe(() => {
        const next = shown();
        if (next !== last) {
          last = next;
          this.changed();
        }
      });
      this.sessions.set(note.id, session);
      this.changed();
    }
    return session;
  }

  close(noteId: string, keepUnsaved = true) {
    this.sessions.get(noteId)?.dispose(keepUnsaved);
    // A note that was not opened here can still have text kept from before.
    if (!keepUnsaved) removeDraft(this.accountId, noteId);
    if (this.sessions.delete(noteId)) this.changed();
  }

  hasUnsaved(): boolean {
    return [...this.sessions.values()].some((session) => session.isDirty());
  }

  async flushAll(): Promise<boolean> {
    const results = await Promise.all(
      [...this.sessions.values()].map((session) => session.flush()),
    );
    return results.every(Boolean);
  }

  keepDrafts() {
    for (const session of this.sessions.values()) session.keepDraft();
  }

  suspend() {
    for (const session of this.sessions.values()) session.suspend();
  }

  resume() {
    for (const session of this.sessions.values()) session.resume();
  }

  private changed() {
    this.snapshot = [...this.sessions.values()];
    for (const listener of this.listeners) listener();
  }
}

const stores = new Map<string, SessionStore>();

/** The store of the account that is now using Notes. */
export function storeFor(accountId: string): SessionStore {
  let store = stores.get(accountId);
  if (!store) {
    store = new SessionStore(accountId);
    stores.set(accountId, store);
  }
  return store;
}

/** Lets the signed-in account save, and stops every other. With null, all stop. */
export function activate(accountId: string | null) {
  for (const [id, store] of stores) {
    if (id === accountId) store.resume();
    else store.suspend();
  }
}

/** Forgets every store. For tests, which share this module between cases. */
export function resetStores() {
  for (const store of stores.values()) {
    for (const session of store.getSessions()) session.dispose(false);
  }
  stores.clear();
}

const signOutWait = 10_000;

registerSignOutGuard({
  accountChanged: activate,
  async beforeSignOut(accountId) {
    const store = stores.get(accountId);
    if (!store) return false;
    // A server that does not answer must not stop the user from signing out.
    await Promise.race([
      store.flushAll(),
      new Promise((resolve) => window.setTimeout(resolve, signOutWait)),
    ]);
    return store.hasUnsaved();
  },
  signedOut(accountId) {
    // Unsaved text stays in this browser, for this account only. Everything else goes.
    const store = stores.get(accountId);
    store?.suspend();
    for (const session of store?.getSessions() ?? []) session.dispose();
    stores.delete(accountId);
    clearWorkspace(accountId);
  },
});

window.addEventListener('beforeunload', (event) => {
  let unsaved = false;
  for (const store of stores.values()) {
    store.keepDrafts();
    unsaved ||= store.hasUnsaved();
  }
  if (unsaved) event.preventDefault();
});

// Save at once when the user looks away.
const saveNow = () => {
  for (const store of stores.values()) void store.flushAll();
};
window.addEventListener('blur', saveNow);
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'hidden') saveNow();
});
