import type { JSONContent } from '@tiptap/core';
import { getJson, requestJson } from '../../shared/api/http';
import { parsePaged, type Paged } from '../../shared/api/paging';
import {
  asCount,
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';

export type AssociationMode = 'inherit' | 'project' | 'none';
export type AttachmentKind = 'image' | 'file';

/** What a folder or note states about its project. A project is named exactly when the mode is `project`. */
export interface AssociationInput {
  mode: AssociationMode;
  projectId: string | null;
}

/** The project that applies, as the server worked it out. */
export interface EffectiveProject {
  projectId: string | null;
  projectName: string | null;
  source: 'none' | 'explicit' | 'inherited';
  sourceFolderId: string | null;
  sourceFolderName: string | null;
}

export interface ProjectAssociation extends AssociationInput {
  projectName: string | null;
  projectArchived: boolean;
  effective: EffectiveProject;
}

export interface NoteFolder {
  id: string;
  parentFolderId: string | null;
  name: string;
  position: number;
  version: string;
  createdUtc: string;
  updatedUtc: string;
  projectAssociation: ProjectAssociation;
}

export interface NoteSummary {
  id: string;
  folderId: string | null;
  title: string;
  position: number;
  version: string;
  createdUtc: string;
  updatedUtc: string;
  projectAssociation: ProjectAssociation;
}

export interface NoteTree {
  folders: NoteFolder[];
  notes: NoteSummary[];
}

export interface Attachment {
  id: string;
  fileName: string;
  kind: AttachmentKind;
  contentType: string;
  sizeBytes: number;
  createdUtc: string;
  /** Whether the saved document shows or names the file. */
  referenced: boolean;
}

export interface Note extends NoteSummary {
  content: JSONContent;
  attachments: Attachment[];
}

export interface SavedNote {
  title: string;
  version: string;
  updatedUtc: string;
  projectAssociation: ProjectAssociation;
}

export interface FolderDeletion {
  folderCount: number;
  noteCount: number;
  attachmentCount: number;
  attachmentBytes: number;
}

export interface SearchHit {
  id: string;
  title: string;
  folderPath: { id: string; name: string }[];
  snippet: string;
  updatedUtc: string;
}

function parseAssociation(body: unknown): ProjectAssociation {
  const value = asRecord(body);
  const effective = asRecord(value.effective);
  return {
    mode: asOneOf(value.mode, ['inherit', 'project', 'none']),
    projectId: asNullableString(value.projectId),
    projectName: asNullableString(value.projectName),
    projectArchived: value.projectArchived === true,
    effective: {
      projectId: asNullableString(effective.projectId),
      projectName: asNullableString(effective.projectName),
      source: asOneOf(effective.source, ['none', 'explicit', 'inherited']),
      sourceFolderId: asNullableString(effective.sourceFolderId),
      sourceFolderName: asNullableString(effective.sourceFolderName),
    },
  };
}

function parseCommon(value: Record<string, unknown>) {
  return {
    id: asString(value.id),
    position: asCount(value.position),
    version: asString(value.version),
    createdUtc: asString(value.createdUtc),
    updatedUtc: asString(value.updatedUtc),
    projectAssociation: parseAssociation(value.projectAssociation),
  };
}

export function parseFolder(body: unknown): NoteFolder {
  const value = asRecord(body);
  return {
    ...parseCommon(value),
    parentFolderId: asNullableString(value.parentFolderId),
    name: asString(value.name),
  };
}

function parseSummary(body: unknown): NoteSummary {
  const value = asRecord(body);
  return {
    ...parseCommon(value),
    folderId: asNullableString(value.folderId),
    title: asString(value.title),
  };
}

function parseList<T>(value: unknown, parse: (item: unknown) => T): T[] {
  if (!Array.isArray(value)) throw new Error('A list is missing.');
  return value.map(parse);
}

export function parseTree(body: unknown): NoteTree {
  const value = asRecord(body);
  return {
    folders: parseList(value.folders, parseFolder),
    notes: parseList(value.notes, parseSummary),
  };
}

export function parseAttachment(body: unknown): Attachment {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    fileName: asString(value.fileName),
    kind: asOneOf(value.kind, ['image', 'file']),
    contentType: asString(value.contentType),
    sizeBytes: asCount(value.sizeBytes),
    createdUtc: asString(value.createdUtc),
    referenced: value.referenced === true,
  };
}

export function parseNote(body: unknown): Note {
  const value = asRecord(body);
  const content = asRecord(value.content);
  if (content.type !== 'doc') throw new Error('The content is not a document.');
  return {
    ...parseSummary(value),
    content: content as JSONContent,
    attachments: parseList(value.attachments, parseAttachment),
  };
}

function parseSaved(body: unknown): SavedNote {
  const value = asRecord(body);
  return {
    title: asString(value.title),
    version: asString(value.version),
    updatedUtc: asString(value.updatedUtc),
    projectAssociation: parseAssociation(value.projectAssociation),
  };
}

function parseMoved(body: unknown): { effectiveChangedCount: number } {
  return {
    effectiveChangedCount: asCount(asRecord(body).effectiveChangedCount),
  };
}

function parseDeletion(body: unknown): FolderDeletion {
  const value = asRecord(body);
  return {
    folderCount: asCount(value.folderCount),
    noteCount: asCount(value.noteCount),
    attachmentCount: asCount(value.attachmentCount),
    attachmentBytes: asCount(value.attachmentBytes),
  };
}

function parseHit(body: unknown): SearchHit {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    title: asString(value.title),
    folderPath: parseList(value.folderPath, (item) => {
      const folder = asRecord(item);
      return { id: asString(folder.id), name: asString(folder.name) };
    }),
    snippet: asString(value.snippet),
    updatedUtc: asString(value.updatedUtc),
  };
}

const nothing = () => undefined;
const notes = '/api/v1/notes';
const folders = '/api/v1/note-folders';
const notePath = (id: string) => `${notes}/${encodeURIComponent(id)}`;
const folderPath = (id: string) => `${folders}/${encodeURIComponent(id)}`;

export function getTree(signal?: AbortSignal): Promise<NoteTree> {
  return getJson(`${notes}/tree`, parseTree, signal);
}

export function getNote(id: string, signal?: AbortSignal): Promise<Note> {
  return getJson(notePath(id), parseNote, signal);
}

export function createNote(
  title: string,
  folderId: string | null,
): Promise<Note> {
  return requestJson('POST', notes, {
    body: { title, folderId },
    parse: parseNote,
  });
}

export interface NoteSave {
  title: string;
  content: JSONContent;
  projectAssociation: AssociationInput;
  version: string;
}

export function saveNote(id: string, save: NoteSave): Promise<SavedNote> {
  return requestJson('PUT', notePath(id), { body: save, parse: parseSaved });
}

export function moveNote(
  id: string,
  folderId: string | null,
  position: number | null,
): Promise<{ effectiveChangedCount: number }> {
  return requestJson('POST', `${notePath(id)}/move`, {
    body: { folderId, position },
    parse: parseMoved,
  });
}

export function deleteNote(id: string): Promise<void> {
  return requestJson('DELETE', notePath(id), { parse: nothing });
}

export function createFolder(
  name: string,
  parentFolderId: string | null,
): Promise<NoteFolder> {
  return requestJson('POST', folders, {
    body: { name, parentFolderId },
    parse: parseFolder,
  });
}

export function updateFolder(
  id: string,
  update: {
    name: string;
    projectAssociation: AssociationInput;
    version: string;
  },
): Promise<NoteFolder> {
  return requestJson('PUT', folderPath(id), {
    body: update,
    parse: parseFolder,
  });
}

export function moveFolder(
  id: string,
  parentFolderId: string | null,
  position: number | null,
): Promise<{ effectiveChangedCount: number }> {
  return requestJson('POST', `${folderPath(id)}/move`, {
    body: { parentFolderId, position },
    parse: parseMoved,
  });
}

export function getDeletionSummary(id: string): Promise<FolderDeletion> {
  return getJson(`${folderPath(id)}/deletion-summary`, parseDeletion);
}

export function deleteFolder(id: string): Promise<FolderDeletion> {
  return requestJson('DELETE', folderPath(id), { parse: parseDeletion });
}

/** The most results one search shows. */
export const searchLimit = 200;

export function searchNotes(
  search: string,
  signal?: AbortSignal,
): Promise<Paged<SearchHit>> {
  const query = new URLSearchParams({
    q: search,
    pageSize: String(searchLimit),
  });
  return getJson(`${notes}/search?${query}`, parsePaged(parseHit), signal);
}

export const maxImageBytes = 10 * 1024 * 1024;
export const maxFileBytes = 25 * 1024 * 1024;
export const imageExtensions = ['.png', '.jpg', '.jpeg', '.gif', '.webp'];
export const acceptedExtensions = [
  ...imageExtensions,
  '.pdf',
  '.docx',
  '.xlsx',
  '.pptx',
  '.txt',
  '.csv',
  '.md',
];

export function uploadAttachment(
  noteId: string,
  file: File,
): Promise<Attachment> {
  const form = new FormData();
  form.append('file', file, file.name);
  return requestJson('POST', `${notePath(noteId)}/attachments`, {
    body: form,
    parse: parseAttachment,
  });
}

export function deleteAttachment(noteId: string, id: string): Promise<void> {
  return requestJson(
    'DELETE',
    `${notePath(noteId)}/attachments/${encodeURIComponent(id)}`,
    { parse: nothing },
  );
}

/** Where a file is read from. An image is sent to be shown, unless a download is asked for. */
export function attachmentUrl(
  noteId: string,
  id: string,
  download = false,
): string {
  return `${notePath(noteId)}/attachments/${encodeURIComponent(id)}${download ? '?download=true' : ''}`;
}

export function sizeText(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  if (bytes >= 1024) return `${Math.round(bytes / 1024)} KB`;
  return `${bytes} bytes`;
}
