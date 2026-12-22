import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { defaultAccount, stubApi, type FakeApi } from '../../test/fakeApi';
import { textDoc } from '../../test/fakeNotes';
import { jsonResponse } from '../../test/responses';
import { getNote } from './api';
import { debounceMs, maxWaitMs, NoteSession } from './noteSession';
import { loadDraft, saveDraft } from './storage';

const me = defaultAccount.id;
const savePath = /\/api\/v1\/notes\/[^/]+$/;

let api: FakeApi;
let onSaved: (treeChanged: boolean) => void;

beforeEach(() => {
  api = stubApi({ signedInAs: defaultAccount });
  onSaved = vi.fn();
});

afterEach(() => {
  vi.useRealTimers();
});

async function open(title = 'Note', text = 'start') {
  const note = api.notes.addNote(me, { title, text });
  const session = new NoteSession(me, await getNote(note.id), onSaved);
  vi.useFakeTimers();
  return { note, session };
}

const tick = (ms = 0) => vi.advanceTimersByTimeAsync(ms);
const puts = () => api.matching('PUT', savePath);
const type = (session: NoteSession, text: string) =>
  session.edit({ content: textDoc(text) });
const bodyOf = (index: number) =>
  puts()[index]!.body as { title: string; content: unknown; version: string };

const problem = (status: number, extra: object = {}) =>
  jsonResponse(
    { title: 'Refused', status, ...extra },
    { status },
    'application/problem+json',
  );

describe('autosave', () => {
  it('saves once, a pause after the last change', async () => {
    const { note, session } = await open();

    type(session, 'a');
    await tick(debounceMs - 100);
    type(session, 'ab');
    await tick(debounceMs - 100);
    expect(puts()).toHaveLength(0);
    expect(session.getState().status).toBe('editing');

    await tick(100);
    expect(puts()).toHaveLength(1);
    expect(bodyOf(0).content).toEqual(textDoc('ab'));
    expect(session.getState().status).toBe('saved');
    expect(session.isDirty()).toBe(false);
    expect(note.content).toEqual(textDoc('ab'));
    expect(onSaved).toHaveBeenCalledWith(false);
  });

  it('does not wait for a pause longer than the maximum', async () => {
    const { session } = await open();

    for (let time = 0; time < maxWaitMs; time += 1000) {
      type(session, `at ${time}`);
      await tick(1000);
    }

    expect(puts()).toHaveLength(1);
  });

  it('keeps one save in flight, and sends what changed meanwhile after it, over the new version', async () => {
    const { note, session } = await open();
    const release = api.holdOnce('PUT', savePath);

    type(session, 'first');
    await tick(debounceMs);
    expect(session.getState().status).toBe('saving');
    type(session, 'second');
    await tick(debounceMs * 3);
    expect(puts()).toHaveLength(1);

    release();
    await tick(debounceMs);

    expect(puts()).toHaveLength(2);
    expect(bodyOf(1).version).not.toBe(bodyOf(0).version);
    expect(note.content).toEqual(textDoc('second'));
    expect(session.getState().status).toBe('saved');
  });

  it('tries a failed save again with growing pauses, keeping a copy until it succeeds', async () => {
    const { note, session } = await open();
    for (let failure = 0; failure < 3; failure += 1) {
      api.once('PUT', savePath, () => problem(500));
    }

    type(session, 'precious');
    await tick(debounceMs);
    expect(session.getState().status).toBe('failed');
    expect(loadDraft(me, note.id)?.content).toEqual(textDoc('precious'));

    await tick(1999);
    expect(puts()).toHaveLength(1);
    await tick(1);
    expect(puts()).toHaveLength(2);
    await tick(5000);
    expect(puts()).toHaveLength(3);
    await tick(15_000);

    expect(puts()).toHaveLength(4);
    expect(session.getState().status).toBe('saved');
    expect(loadDraft(me, note.id)).toBeNull();
  });

  it('retries at once when asked', async () => {
    const { session } = await open();
    api.once('PUT', savePath, () => {
      throw new TypeError('Failed to fetch');
    });
    type(session, 'x');
    await tick(debounceMs);

    session.retry();
    await tick();

    expect(session.getState().status).toBe('saved');
  });

  it('holds back a note without a title, and saves when it has one', async () => {
    const { note, session } = await open();

    session.edit({ title: '  ' });
    type(session, 'body');
    await tick(maxWaitMs);
    expect(session.getState().status).toBe('titleRequired');
    expect(puts()).toHaveLength(0);
    expect(await session.flush()).toBe(false);
    expect(loadDraft(me, note.id)?.content).toEqual(textDoc('body'));

    session.edit({ title: ' Named ' });
    await tick(debounceMs);

    expect(bodyOf(0).title).toBe('Named');
    expect(session.getState().status).toBe('saved');
  });

  it('saves over a version that moved on only because the note was moved', async () => {
    const { note, session } = await open();
    api.notes.touch(note);

    type(session, 'mine');
    await tick(debounceMs);

    expect(puts()).toHaveLength(2);
    expect(session.getState().status).toBe('saved');
    expect(note.content).toEqual(textDoc('mine'));
  });

  it('counts a save whose answer was lost as saved', async () => {
    const { note, session } = await open();
    api.once('PUT', savePath, () => {
      // The server took the change, and the answer never arrived.
      note.content = textDoc('arrived');
      api.notes.touch(note);
      throw new TypeError('Failed to fetch');
    });

    type(session, 'arrived');
    await tick(debounceMs);
    await tick(2000);

    expect(session.getState().status).toBe('saved');
    expect(puts()).toHaveLength(2);
  });

  it('never writes over a change made elsewhere without the user', async () => {
    const { note, session } = await open();
    note.content = textDoc('theirs');
    api.notes.touch(note);

    type(session, 'mine');
    await tick(debounceMs);
    await tick(maxWaitMs);

    expect(session.getState().status).toBe('conflict');
    expect(puts()).toHaveLength(1);
    expect(note.content).toEqual(textDoc('theirs'));
    expect(await session.flush()).toBe(false);
    // No further typing is taken until the user chooses.
    type(session, 'more');
    expect(session.getState().content).toEqual(textDoc('mine'));
  });

  it('reloads the latest version, keeping the text the user had', async () => {
    const { note, session } = await open('Mine', 'start');
    note.content = textDoc('theirs');
    api.notes.touch(note);
    type(session, 'my words');
    await tick(debounceMs);

    await session.reloadLatest();

    expect(session.getState()).toMatchObject({
      status: 'saved',
      content: textDoc('theirs'),
      recovered: 'Mine\n\nmy words',
      generation: 1,
    });
    expect(session.isDirty()).toBe(false);
    expect(loadDraft(me, note.id)).toBeNull();
  });

  it('writes over the other version when the user says so', async () => {
    const { note, session } = await open();
    note.content = textDoc('theirs');
    api.notes.touch(note);
    type(session, 'mine');
    await tick(debounceMs);

    await session.keepMine();

    expect(session.getState().status).toBe('saved');
    expect(note.content).toEqual(textDoc('mine'));
  });

  it('keeps the text when the session has ended, and saves it after signing in again', async () => {
    const { note, session } = await open();
    api.expireSession();

    type(session, 'kept');
    await tick(debounceMs);

    expect(session.getState().status).toBe('signedOut');
    expect(loadDraft(me, note.id)?.content).toEqual(textDoc('kept'));

    api.current = api.accounts.get(defaultAccount.email)!;
    session.resume();
    await tick();

    expect(note.content).toEqual(textDoc('kept'));
  });

  it('says so when the note was deleted elsewhere', async () => {
    const { session } = await open();
    api.notes.notes = [];

    type(session, 'orphan');
    await tick(debounceMs);

    expect(session.getState().status).toBe('gone');
  });

  it('offers unsaved text found on the device, and applies it only when asked', async () => {
    const note = api.notes.addNote(me, { title: 'Note', text: 'saved' });
    saveDraft(me, note.id, {
      title: 'Note',
      content: textDoc('unsaved'),
      association: { mode: 'inherit', projectId: null },
      version: note.version,
    });
    const session = new NoteSession(me, await getNote(note.id), onSaved);
    vi.useFakeTimers();

    expect(session.getState().content).toEqual(textDoc('saved'));
    expect(session.getState().draft).not.toBeNull();
    session.restoreDraft();
    await tick();

    expect(note.content).toEqual(textDoc('unsaved'));
    expect(loadDraft(me, note.id)).toBeNull();
  });

  it('asks before restoring text written over an older version', async () => {
    const note = api.notes.addNote(me, { title: 'Note', text: 'newer' });
    saveDraft(me, note.id, {
      title: 'Note',
      content: textDoc('older work'),
      association: { mode: 'inherit', projectId: null },
      version: 'long ago',
    });
    const session = new NoteSession(me, await getNote(note.id), onSaved);
    vi.useFakeTimers();

    session.restoreDraft();
    await tick(maxWaitMs);

    expect(session.getState().status).toBe('conflict');
    expect(puts()).toHaveLength(0);
  });

  it('sends nothing while suspended', async () => {
    const { session } = await open();

    type(session, 'x');
    session.suspend();
    await tick(maxWaitMs);

    expect(puts()).toHaveLength(0);
  });
});

describe('text kept in the browser', () => {
  /** A session opened anew on the note, as after a reload. */
  async function reopen(id: string) {
    vi.useRealTimers();
    const session = new NoteSession(me, await getNote(id), onSaved);
    vi.useFakeTimers();
    return session;
  }

  /** Text that was typed and never sent, left behind by a page that closed. */
  async function leftBehind() {
    const { note, session } = await open();
    type(session, 'work');
    session.suspend();
    session.dispose();
    return note;
  }

  it('is still asked about after a reload, while the question has not been answered', async () => {
    const note = await leftBehind();
    note.content = textDoc('theirs');
    api.notes.touch(note);

    const first = await reopen(note.id);
    first.restoreDraft();
    await tick(1000);
    first.dispose();
    const second = await reopen(note.id);
    second.restoreDraft();
    await tick(maxWaitMs);

    expect(second.getState().status).toBe('conflict');
    expect(puts()).toHaveLength(0);
    expect(note.content).toEqual(textDoc('theirs'));
  });

  it('is restored without a question when the note was only moved', async () => {
    const note = await leftBehind();
    api.notes.touch(note);

    const session = await reopen(note.id);
    session.restoreDraft();
    await tick();

    expect(session.getState().status).toBe('saved');
    expect(note.content).toEqual(textDoc('work'));
  });

  it('keeps a project that was changed elsewhere, when the draft did not change it', async () => {
    const note = await leftBehind();
    note.mode = 'none';
    api.notes.touch(note);

    const session = await reopen(note.id);
    session.restoreDraft();
    await tick();

    expect(session.getState().status).toBe('saved');
    expect(note.mode).toBe('none');
    expect(note.content).toEqual(textDoc('work'));
  });
});

describe('a file that has gone', () => {
  it('is looked for again after a growing pause when the note cannot be read', async () => {
    const { session } = await open();
    api.once('PUT', savePath, () =>
      problem(409, { code: 'attachment_missing' }),
    );
    api.once('GET', savePath, () => problem(500));

    type(session, 'x');
    await tick(debounceMs);

    expect(session.getState().status).toBe('failed');
    await tick(1999);
    expect(puts()).toHaveLength(1);
    await tick(1);
    expect(puts()).toHaveLength(2);
  });
});
