import type { JSONContent } from '@tiptap/core';
import type { AssociationInput } from './api';

/*
 * What Notes keeps in this browser, always under the account's identifier so that one user never sees another's.
 * Open tabs and open folders are identifiers only. A draft holds a note's text, and exists only while that text has
 * not reached the server. Every access is guarded: storage can be full, blocked or edited by hand.
 */

const prefix = 'nexus.notes.';

export interface Workspace {
  tabs: string[];
  active: string | null;
  expanded: string[];
}

export interface Draft {
  title: string;
  content: JSONContent;
  association: AssociationInput;
  /** The version of the note that the text was written over. */
  version: string;
  /**
   * What the note held at that version. A version also moves when the note is only moved or renumbered, and this tells
   * that apart from a change to the note itself.
   */
  base?: DraftBase;
}

export interface DraftBase {
  /** Stands for the title and text. */
  fingerprint: string;
  association: AssociationInput;
}

const workspaceKey = (accountId: string) => `${prefix}workspace.${accountId}`;
const draftKey = (accountId: string, noteId: string) =>
  `${prefix}draft.${accountId}.${noteId}`;

function read(key: string): unknown {
  try {
    const text = window.localStorage.getItem(key);
    return text === null ? null : (JSON.parse(text) as unknown);
  } catch {
    return null;
  }
}

/** Whether the value was kept. */
function write(key: string, value: unknown): boolean {
  try {
    window.localStorage.setItem(key, JSON.stringify(value));
    return true;
  } catch {
    return false;
  }
}

function remove(key: string) {
  try {
    window.localStorage.removeItem(key);
  } catch {
    // Nothing to do: storage that cannot be written holds nothing of this session.
  }
}

const strings = (value: unknown): string[] =>
  Array.isArray(value)
    ? value.filter((item): item is string => typeof item === 'string')
    : [];

export function loadWorkspace(accountId: string): Workspace {
  const value = read(workspaceKey(accountId)) as Partial<Workspace> | null;
  const tabs = [...new Set(strings(value?.tabs))];
  const active = typeof value?.active === 'string' ? value.active : null;
  return {
    tabs,
    active: active !== null && tabs.includes(active) ? active : null,
    expanded: strings(value?.expanded),
  };
}

export function saveWorkspace(accountId: string, workspace: Workspace) {
  write(workspaceKey(accountId), workspace);
}

export function clearWorkspace(accountId: string) {
  remove(workspaceKey(accountId));
}

export function loadDraft(accountId: string, noteId: string): Draft | null {
  const value = read(draftKey(accountId, noteId)) as Partial<Draft> | null;
  if (
    typeof value?.title !== 'string' ||
    typeof value.version !== 'string' ||
    value.content?.type !== 'doc' ||
    typeof value.association?.mode !== 'string'
  ) {
    return null;
  }
  const { base } = value;
  return {
    ...(value as Draft),
    base:
      typeof base?.fingerprint === 'string' &&
      typeof base.association?.mode === 'string'
        ? base
        : undefined,
  };
}

export function saveDraft(
  accountId: string,
  noteId: string,
  draft: Draft,
): boolean {
  return write(draftKey(accountId, noteId), draft);
}

export function removeDraft(accountId: string, noteId: string) {
  remove(draftKey(accountId, noteId));
}
