import type { JSONContent } from '@tiptap/core';
import { ApiError } from '../../shared/api/http';
import { conflictCode } from '../../shared/api/formErrors';
import {
  getNote,
  saveNote,
  type AssociationInput,
  type Attachment,
  type Note,
} from './api';
import {
  plainText,
  sameContent,
  textFingerprint,
  withoutFiles,
} from './content';
import { loadDraft, removeDraft, saveDraft, type Draft } from './storage';

/*
 * One open note, and the saving of it. It lives outside the components, so that switching tabs, or leaving Notes and
 * coming back, never loses a change. The rules:
 *
 * - A change is saved after a pause, and no later than a while after the first unsaved one.
 * - One save is in flight at a time, and each carries the version that the previous one returned.
 * - A failed save keeps the text, and a copy in this browser, and is tried again.
 * - A newer version on the server is never written over without the user's choice.
 */

export const debounceMs = 1500;
export const maxWaitMs = 10_000;
export const retryDelaysMs = [2000, 5000, 15_000, 30_000];
const draftDelayMs = 300;
const attachmentMissingCode = 'attachment_missing';

export type SaveStatus =
  | 'saved'
  | 'editing'
  | 'saving'
  | 'failed'
  | 'conflict'
  | 'titleRequired'
  | 'signedOut'
  | 'gone';

export interface SessionState {
  title: string;
  content: JSONContent;
  association: AssociationInput;
  attachments: Attachment[];
  status: SaveStatus;
  /** Why the last save failed. */
  message: string | null;
  createdUtc: string;
  updatedUtc: string;
  /** Changes when the content was replaced from outside the editor, which is then made again. */
  generation: number;
  /** Unsaved text found when the note was opened, which waits for the user's choice. */
  draft: Draft | null;
  /** The user's text that another version replaced, kept until it is dismissed. */
  recovered: string | null;
  /** Something the user should know that is not the save status. */
  notice: string | null;
}

export interface SessionChange {
  title?: string;
  content?: JSONContent;
  association?: AssociationInput;
}

interface Snapshot {
  title: string;
  content: JSONContent;
  association: AssociationInput;
}

const snapshotOf = (note: Note): Snapshot => ({
  title: note.title,
  content: note.content,
  association: {
    mode: note.projectAssociation.mode,
    projectId: note.projectAssociation.projectId,
  },
});

const sameAssociation = (a: AssociationInput, b: AssociationInput) =>
  a.mode === b.mode && a.projectId === b.projectId;

const sameSnapshot = (a: Snapshot, b: Snapshot) =>
  a.title === b.title &&
  sameAssociation(a.association, b.association) &&
  sameContent(a.content, b.content);

export class NoteSession {
  private state: SessionState;
  private version: string;
  /** What the server holds at that version. */
  private base: Snapshot;
  /**
   * Set while restored text waits for the user because the note has changed since it was written. The browser's copy
   * goes on naming what it was written over, so that the question is asked again after a reload.
   */
  private origin: Pick<Draft, 'version' | 'base'> | null = null;
  private revision = 0;
  private savedRevision = 0;
  private failures = 0;
  private reconciliations = 0;
  private suspended = false;
  private disposed = false;
  /** Set when a refused save can be sent again at once. */
  private sendAgain = false;
  private running: Promise<void> | null = null;
  private debounceTimer: number | undefined;
  private maxWaitTimer: number | undefined;
  private retryTimer: number | undefined;
  private draftTimer: number | undefined;
  private readonly listeners = new Set<() => void>();

  readonly accountId: string;
  readonly noteId: string;
  /** Told after each save, with whether what the tree shows of the note changed. */
  private readonly onSaved: (treeChanged: boolean) => void;

  constructor(
    accountId: string,
    note: Note,
    onSaved: (treeChanged: boolean) => void,
  ) {
    this.accountId = accountId;
    this.noteId = note.id;
    this.onSaved = onSaved;
    this.version = note.version;
    this.base = snapshotOf(note);

    let draft = loadDraft(accountId, note.id);
    if (
      draft &&
      sameSnapshot({ ...draft, title: draft.title.trim() }, snapshotOf(note))
    ) {
      removeDraft(accountId, note.id);
      draft = null;
    }

    this.state = {
      ...this.base,
      attachments: note.attachments,
      status: 'saved',
      message: null,
      createdUtc: note.createdUtc,
      updatedUtc: note.updatedUtc,
      generation: 0,
      draft,
      recovered: null,
      notice: null,
    };
  }

  getState = (): SessionState => this.state;

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  /** Whether there is a change that the server does not have. */
  isDirty(): boolean {
    return this.revision > this.savedRevision;
  }

  edit(change: SessionChange) {
    if (this.state.draft || this.state.status === 'conflict') return;
    this.revision += 1;
    const title = change.title ?? this.state.title;
    let status = this.state.status;
    if (status !== 'gone' && status !== 'signedOut') {
      if (title.trim() === '') status = 'titleRequired';
      else if (
        status === 'saved' ||
        status === 'titleRequired' ||
        (status === 'failed' && this.retryTimer === undefined)
      ) {
        status = 'editing';
      }
    }
    this.set({ ...change, status });
    this.draftTimer ??= window.setTimeout(() => this.keepDraft(), draftDelayMs);
    this.schedule();
  }

  /** Saves now what is unsaved. Resolves to whether everything is on the server. */
  async flush(): Promise<boolean> {
    this.clearSaveTimers();
    for (;;) {
      if (!this.isDirty() && !this.running) return true;
      const before = this.savedRevision;
      const version = this.version;
      await this.save();
      const progressed =
        this.savedRevision !== before || this.version !== version;
      if (!progressed) return !this.isDirty();
    }
  }

  /** Tries again at once after a failure. */
  retry() {
    this.clearTimer('retryTimer');
    void this.save();
  }

  /** Writes the browser's copy at once, as before the page is closed. */
  keepDraft() {
    this.clearTimer('draftTimer');
    if (!this.isDirty() || this.state.draft) return;
    const kept = saveDraft(this.accountId, this.noteId, {
      title: this.state.title,
      content: this.state.content,
      association: this.state.association,
      ...(this.origin ?? {
        version: this.version,
        base: {
          fingerprint: textFingerprint(this.base.title, this.base.content),
          association: this.base.association,
        },
      }),
    });
    if (!kept) {
      this.set({
        notice:
          'This browser could not keep a copy of your unsaved text. Keep this page open until the note is saved.',
      });
    }
  }

  /** Stops saving, as when another account takes over the browser. */
  suspend() {
    this.keepDraft();
    this.suspended = true;
    this.clearSaveTimers();
    this.clearTimer('retryTimer');
  }

  resume() {
    if (!this.suspended && this.state.status !== 'signedOut') return;
    this.suspended = false;
    const { status } = this.state;
    if (this.isDirty() && status !== 'conflict' && status !== 'gone') {
      this.set({ status: 'editing' });
      void this.save();
    }
  }

  /** Stops for good: the tab was closed, or the note deleted. */
  dispose(keepUnsaved = true) {
    if (keepUnsaved) this.keepDraft();
    this.disposed = true;
    this.clearSaveTimers();
    this.clearTimer('retryTimer');
    this.clearTimer('draftTimer');
    if (!keepUnsaved) removeDraft(this.accountId, this.noteId);
    this.listeners.clear();
  }

  addAttachment(attachment: Attachment) {
    this.set({ attachments: [...this.state.attachments, attachment] });
  }

  removeAttachment(id: string) {
    this.set({
      attachments: this.state.attachments.filter((item) => item.id !== id),
    });
  }

  markGone() {
    this.keepDraft();
    this.clearSaveTimers();
    this.clearTimer('retryTimer');
    this.set({ status: 'gone' });
  }

  dismissRecovered() {
    this.set({ recovered: null });
  }

  dismissNotice() {
    this.set({ notice: null });
  }

  restoreDraft() {
    const draft = this.state.draft;
    if (!draft) return;
    this.revision += 1;
    // Text written over an older title or text is not saved over a newer one without the user's say.
    const association = this.associationFor(draft);
    const stale = association === null;
    if (stale) this.origin = { version: draft.version, base: draft.base };
    this.set({
      title: draft.title,
      content: draft.content,
      association: association ?? draft.association,
      generation: this.state.generation + 1,
      draft: null,
      status: stale ? 'conflict' : 'editing',
    });
    this.keepDraft();
    if (!stale) void this.save();
  }

  /** The project state to save restored text with, or null when the user has to choose between it and the server. */
  private associationFor(draft: Draft): AssociationInput | null {
    if (draft.version === this.version) return draft.association;
    const { base } = draft;
    if (
      !base ||
      base.fingerprint !== textFingerprint(this.base.title, this.base.content)
    ) {
      return null;
    }
    // As in `reconcile`: only the side that changed the project is followed.
    if (sameAssociation(draft.association, base.association)) {
      return this.base.association;
    }
    return sameAssociation(this.base.association, base.association) ||
      sameAssociation(this.base.association, draft.association)
      ? draft.association
      : null;
  }

  discardDraft() {
    removeDraft(this.accountId, this.noteId);
    this.set({ draft: null });
  }

  /** Takes the server's version, keeping the user's text where it can be copied from. */
  async reloadLatest() {
    const server = await this.fetch();
    if (!server) return;
    const recovered = `${this.state.title}\n\n${plainText(this.state.content)}`;
    this.replaceWith(server);
    this.set({ recovered });
  }

  /** Saves the user's version over the server's. The caller has asked the user. */
  async keepMine() {
    const server = await this.fetch();
    if (!server) return;
    const theirs = snapshotOf(server);
    const association = sameAssociation(
      this.state.association,
      this.origin?.base?.association ?? this.base.association,
    )
      ? theirs.association
      : this.state.association;
    this.origin = null;
    this.version = server.version;
    this.base = theirs;
    this.revision += 1;
    this.set({
      association,
      attachments: server.attachments,
      status: 'editing',
    });
    await this.save();
  }

  /** Finds out whether the note still exists, after the tree was read without it. */
  async verify() {
    try {
      await getNote(this.noteId);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) this.markGone();
    }
  }

  /** Reads the note again if nothing here is unsaved, to show a change made elsewhere. */
  async refresh(treeVersion: string) {
    const idle = () =>
      !this.isDirty() &&
      !this.running &&
      !this.state.draft &&
      this.state.status === 'saved';
    if (!idle() || treeVersion === this.version) return;
    let server: Note;
    try {
      server = await getNote(this.noteId);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) this.markGone();
      return;
    }
    if (!idle() || server.version === this.version) return;
    this.replaceWith(server);
  }

  private replaceWith(server: Note) {
    const theirs = snapshotOf(server);
    const changed = !sameContent(theirs.content, this.state.content);
    this.origin = null;
    this.version = server.version;
    this.base = theirs;
    this.savedRevision = this.revision;
    this.clearSaveTimers();
    this.clearTimer('retryTimer');
    removeDraft(this.accountId, this.noteId);
    this.set({
      ...theirs,
      attachments: server.attachments,
      updatedUtc: server.updatedUtc,
      status: 'saved',
      message: null,
      generation: this.state.generation + (changed ? 1 : 0),
    });
    this.onSaved(true);
  }

  private async fetch(): Promise<Note | null> {
    try {
      return await getNote(this.noteId);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) this.markGone();
      else {
        this.set({
          notice:
            'The latest version could not be loaded. Your text is still here. Try again.',
        });
      }
      return null;
    }
  }

  private schedule() {
    // While a retry is waiting, it will carry the newer text.
    if (this.suspended || this.retryTimer !== undefined) return;
    this.clearTimer('debounceTimer');
    this.debounceTimer = window.setTimeout(() => void this.save(), debounceMs);
    this.maxWaitTimer ??= window.setTimeout(() => void this.save(), maxWaitMs);
  }

  private clearTimer(
    name: 'debounceTimer' | 'maxWaitTimer' | 'retryTimer' | 'draftTimer',
  ) {
    window.clearTimeout(this[name]);
    this[name] = undefined;
  }

  private clearSaveTimers() {
    this.clearTimer('debounceTimer');
    this.clearTimer('maxWaitTimer');
  }

  private save(): Promise<void> {
    this.clearSaveTimers();
    // A change made while a save is in flight goes with the next one.
    if (this.running) return this.running;
    const running = this.attempt().finally(() => {
      this.running = null;
      const { status } = this.state;
      if (this.sendAgain) {
        this.sendAgain = false;
        void this.save();
      } else if (
        this.isDirty() &&
        !this.disposed &&
        (status === 'editing' || status === 'saving')
      ) {
        this.schedule();
      }
    });
    this.running = running;
    return running;
  }

  private async attempt() {
    const { status, draft, title } = this.state;
    if (
      this.suspended ||
      this.disposed ||
      draft ||
      status === 'conflict' ||
      status === 'gone' ||
      !this.isDirty()
    ) {
      return;
    }
    if (title.trim() === '') {
      this.set({ status: 'titleRequired' });
      return;
    }
    const revision = this.revision;
    // A block whose file has been deleted is left out: the server would refuse it, and there is nothing to keep.
    const held = new Set(this.state.attachments.map((item) => item.id));
    const sent: Snapshot = {
      title: title.trim(),
      content: withoutFiles(this.state.content, (id) => held.has(id)),
      association: this.state.association,
    };
    this.clearTimer('retryTimer');
    this.set({ status: 'saving', message: null });
    try {
      const saved = await saveNote(this.noteId, {
        title: sent.title,
        content: sent.content,
        projectAssociation: sent.association,
        version: this.version,
      });
      this.accept(
        { ...sent, title: saved.title },
        saved.version,
        saved.updatedUtc,
        revision,
      );
    } catch (error) {
      await this.recover(error, sent, revision);
    }
  }

  private accept(
    saved: Snapshot,
    version: string,
    updatedUtc: string,
    revision: number,
  ) {
    const treeChanged =
      saved.title !== this.base.title ||
      !sameAssociation(saved.association, this.base.association);
    this.version = version;
    this.base = saved;
    this.savedRevision = revision;
    this.failures = 0;
    this.reconciliations = 0;
    if (this.isDirty()) {
      this.set({
        updatedUtc,
        status: this.state.title.trim() ? 'editing' : 'titleRequired',
        message: null,
      });
      this.keepDraft();
    } else {
      this.clearTimer('draftTimer');
      removeDraft(this.accountId, this.noteId);
      this.set({ updatedUtc, status: 'saved', message: null });
    }
    this.onSaved(treeChanged);
  }

  private async recover(error: unknown, sent: Snapshot, revision: number) {
    this.keepDraft();
    const status = error instanceof ApiError ? error.status : null;
    const code = error instanceof ApiError ? error.code : null;
    const message =
      error instanceof Error ? error.message : 'The note could not be saved.';

    if (status === 401) {
      this.set({ status: 'signedOut', message });
    } else if (status === 404) {
      this.set({ status: 'gone', message });
    } else if (status === 409 && code === attachmentMissingCode) {
      await this.dropMissingFiles();
    } else if (status === 409 && code === conflictCode) {
      await this.reconcile(sent, revision);
    } else if (status === 400 || status === 413) {
      // The same request would be refused again. The next change is tried.
      const fields = error instanceof ApiError ? error.fieldErrors : {};
      this.set({
        status: 'failed',
        message: Object.values(fields)[0]?.[0] ?? message,
      });
    } else {
      this.failLater(message);
    }
  }

  private failLater(message: string) {
    this.set({ status: 'failed', message });
    const delay =
      retryDelaysMs[Math.min(this.failures, retryDelaysMs.length - 1)]!;
    this.failures += 1;
    this.clearTimer('retryTimer');
    if (!this.suspended && !this.disposed) {
      this.retryTimer = window.setTimeout(() => {
        this.retryTimer = undefined;
        void this.save();
      }, delay);
    }
  }

  /**
   * The note's version moved on. Moving or renumbering it, or deleting its project, does that too, and loses nothing:
   * only a change to the title or content made elsewhere needs the user.
   */
  private async reconcile(sent: Snapshot, revision: number) {
    let server: Note;
    try {
      server = await getNote(this.noteId);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) {
        this.set({ status: 'gone' });
      } else {
        this.failLater('The note could not be saved.');
      }
      return;
    }
    const theirs = snapshotOf(server);
    this.set({ attachments: server.attachments });

    // Our own save that arrived although its answer did not.
    if (sameSnapshot(theirs, sent)) {
      this.accept(sent, server.version, server.updatedUtc, revision);
      return;
    }

    const textUnchanged =
      theirs.title === this.base.title &&
      sameContent(theirs.content, this.base.content);
    const theirAssociationChanged = !sameAssociation(
      theirs.association,
      this.base.association,
    );
    const ownAssociationChanged = !sameAssociation(
      this.state.association,
      this.base.association,
    );
    this.reconciliations += 1;
    if (
      !textUnchanged ||
      (theirAssociationChanged &&
        ownAssociationChanged &&
        !sameAssociation(theirs.association, this.state.association))
    ) {
      this.set({ status: 'conflict' });
      return;
    }
    if (this.reconciliations > 3) {
      this.failLater('The note keeps changing elsewhere.');
      return;
    }

    this.version = server.version;
    this.base = theirs;
    this.sendAgain = true;
    this.set({
      association: ownAssociationChanged
        ? this.state.association
        : theirs.association,
      status: 'editing',
    });
    this.onSaved(true);
  }

  /** A file that the text still refers to is no longer attached, for example after removal in another window. */
  private async dropMissingFiles() {
    let server: Note;
    try {
      server = await getNote(this.noteId);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) this.markGone();
      // With a growing pause, and a Retry button, rather than at once again.
      else this.failLater('The note could not be saved.');
      return;
    }
    const held = new Set(server.attachments.map((item) => item.id));
    const content = withoutFiles(this.state.content, (id) => held.has(id));
    this.revision += 1;
    this.sendAgain = true;
    this.set({
      attachments: server.attachments,
      content,
      generation: this.state.generation + 1,
      status: 'editing',
      notice:
        'A file that the note referred to no longer exists, so it was taken out of the text.',
    });
  }

  private set(change: Partial<SessionState>) {
    this.state = { ...this.state, ...change };
    for (const listener of this.listeners) listener();
  }
}
