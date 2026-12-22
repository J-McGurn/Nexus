import type { JSONContent } from '@tiptap/core';
import { jsonResponse } from './responses';

/** The note and folder routes of the fake API, with the same rules as the real ones. */

type Mode = 'inherit' | 'project' | 'none';
type Doc = JSONContent;

export interface FakeFolder {
  id: string;
  ownerId: string;
  parentFolderId: string | null;
  name: string;
  position: number;
  mode: Mode;
  projectId: string | null;
  version: string;
  createdUtc: string;
  updatedUtc: string;
}

export interface FakeAttachment {
  id: string;
  fileName: string;
  kind: 'image' | 'file';
  contentType: string;
  sizeBytes: number;
  createdUtc: string;
}

export interface FakeNote {
  id: string;
  ownerId: string;
  folderId: string | null;
  title: string;
  content: Doc;
  attachments: FakeAttachment[];
  position: number;
  mode: Mode;
  projectId: string | null;
  version: string;
  createdUtc: string;
  updatedUtc: string;
}

interface ProjectName {
  id: string;
  ownerId: string;
  name: string;
  status: 'active' | 'archived';
}

type Item = FakeFolder | FakeNote;

/** A document with a paragraph for each line. */
export const textDoc = (...lines: string[]): Doc => ({
  type: 'doc',
  content: lines.map((line) => ({
    type: 'paragraph',
    attrs: { textAlign: null },
    content: line ? [{ type: 'text', text: line }] : undefined,
  })),
});

const textOf = (node: unknown): string => {
  const value = node as { text?: string; content?: unknown[] };
  return value.text ?? (value.content ?? []).map(textOf).join(' ');
};

const referenced = (node: unknown, ids = new Set<string>()) => {
  const value = node as {
    attrs?: { attachmentId?: string };
    content?: unknown[];
  };
  if (value.attrs?.attachmentId) ids.add(value.attrs.attachmentId);
  for (const child of value.content ?? []) referenced(child, ids);
  return ids;
};

const problem = (status: number, title: string, extra: object = {}) =>
  jsonResponse(
    { title, status, ...extra },
    { status },
    'application/problem+json',
  );
const notFound = () => problem(404, 'Not Found');
const invalid = (field: string, message: string) =>
  problem(400, 'One or more validation errors occurred.', {
    errors: { [field]: [message] },
  });
const conflict = (code = 'concurrency_conflict') =>
  problem(409, 'The record was changed elsewhere', { code });
const noContent = () => new Response(null, { status: 204 });

export class FakeNotes {
  folders: FakeFolder[] = [];
  notes: FakeNote[] = [];
  private sequence = 0;
  private readonly projects: () => ProjectName[];

  constructor(projects: () => ProjectName[] = () => []) {
    this.projects = projects;
  }

  private next(): number {
    this.sequence += 1;
    return this.sequence;
  }

  private id(): string {
    return `00000000-0000-7000-8000-${String(this.next()).padStart(12, '0')}`;
  }

  private stamp(): string {
    return new Date(Date.UTC(2026, 0, 1, 12, 0, this.next())).toISOString();
  }

  /** As a change made in another window would. */
  touch(record: Item) {
    record.version = String(this.next());
    record.updatedUtc = this.stamp();
  }

  private siblings(owner: string, parentId: string | null): Item[] {
    const kind = (item: Item) => ('name' in item ? 0 : 1);
    return [
      ...this.folders.filter(
        (folder) =>
          folder.ownerId === owner && folder.parentFolderId === parentId,
      ),
      ...this.notes.filter(
        (note) => note.ownerId === owner && note.folderId === parentId,
      ),
    ].sort(
      (a, b) =>
        a.position - b.position ||
        kind(a) - kind(b) ||
        a.id.localeCompare(b.id),
    );
  }

  private end(owner: string, parentId: string | null): number {
    return (
      Math.max(
        -1,
        ...this.siblings(owner, parentId).map((item) => item.position),
      ) + 1
    );
  }

  addFolder(
    owner: string,
    values: Partial<FakeFolder> & { name: string },
  ): FakeFolder {
    const now = this.stamp();
    const folder: FakeFolder = {
      id: this.id(),
      ownerId: owner,
      parentFolderId: null,
      mode: values.projectId ? 'project' : 'inherit',
      projectId: null,
      version: String(this.next()),
      createdUtc: now,
      updatedUtc: now,
      ...values,
      position:
        values.position ?? this.end(owner, values.parentFolderId ?? null),
    };
    this.folders.push(folder);
    return folder;
  }

  addNote(
    owner: string,
    values: Partial<FakeNote> & { title: string; text?: string },
  ): FakeNote {
    const now = this.stamp();
    const { text, ...rest } = values;
    const note: FakeNote = {
      id: this.id(),
      ownerId: owner,
      folderId: null,
      content: textDoc(text ?? ''),
      attachments: [],
      mode: values.projectId ? 'project' : 'inherit',
      projectId: null,
      version: String(this.next()),
      createdUtc: now,
      updatedUtc: now,
      ...rest,
      position: values.position ?? this.end(owner, values.folderId ?? null),
    };
    this.notes.push(note);
    return note;
  }

  clearProject(projectId: string) {
    for (const item of [...this.folders, ...this.notes]) {
      if (item.projectId === projectId) {
        item.mode = 'none';
        item.projectId = null;
        item.version = String(this.next());
      }
    }
  }

  private effective(
    item: Pick<Item, 'mode' | 'projectId'>,
    parentId: string | null,
  ) {
    let mode = item.mode;
    let projectId = item.projectId;
    let source: 'none' | 'explicit' | 'inherited' = 'explicit';
    let folder: FakeFolder | undefined;
    let parent = parentId;
    while (mode === 'inherit') {
      folder = this.folders.find((candidate) => candidate.id === parent);
      if (!folder) break;
      mode = folder.mode;
      projectId = folder.projectId;
      parent = folder.parentFolderId;
      source = 'inherited';
    }
    const project =
      mode === 'project'
        ? this.projects().find((candidate) => candidate.id === projectId)
        : undefined;
    return {
      projectId: project?.id ?? null,
      projectName: project?.name ?? null,
      source: project ? source : 'none',
      sourceFolderId:
        project && source === 'inherited' ? (folder?.id ?? null) : null,
      sourceFolderName:
        project && source === 'inherited' ? (folder?.name ?? null) : null,
    };
  }

  private association(item: Item, parentId: string | null) {
    const own = this.projects().find(
      (candidate) => candidate.id === item.projectId,
    );
    return {
      mode: item.mode,
      projectId: item.projectId,
      projectName: own?.name ?? null,
      projectArchived: own?.status === 'archived',
      effective: this.effective(item, parentId),
    };
  }

  private folderResponse(folder: FakeFolder) {
    return {
      id: folder.id,
      parentFolderId: folder.parentFolderId,
      name: folder.name,
      position: folder.position,
      version: folder.version,
      createdUtc: folder.createdUtc,
      updatedUtc: folder.updatedUtc,
      projectAssociation: this.association(folder, folder.parentFolderId),
    };
  }

  private summary(note: FakeNote) {
    return {
      id: note.id,
      folderId: note.folderId,
      title: note.title,
      position: note.position,
      version: note.version,
      createdUtc: note.createdUtc,
      updatedUtc: note.updatedUtc,
      projectAssociation: this.association(note, note.folderId),
    };
  }

  private noteResponse(note: FakeNote) {
    const used = referenced(note.content);
    return {
      ...this.summary(note),
      content: note.content,
      attachments: note.attachments.map((attachment) => ({
        ...attachment,
        referenced: used.has(attachment.id),
      })),
    };
  }

  private subtree(folderId: string): string[] {
    const result = [folderId];
    for (let index = 0; index < result.length; index += 1) {
      for (const folder of this.folders) {
        if (folder.parentFolderId === result[index]) result.push(folder.id);
      }
    }
    return result;
  }

  private path(folderId: string | null) {
    const path: { id: string; name: string }[] = [];
    let current = this.folders.find((folder) => folder.id === folderId);
    while (current) {
      path.unshift({ id: current.id, name: current.name });
      const parent = current.parentFolderId;
      current = this.folders.find((folder) => folder.id === parent);
    }
    return path;
  }

  private move(
    owner: string,
    item: Item,
    parentId: string | null,
    position: number | null,
  ): Response {
    const others = this.siblings(owner, parentId).filter(
      (other) => other.id !== item.id,
    );
    const at = position ?? others.length;
    if (at < 0 || at > others.length) {
      return invalid('position', 'The position is outside the list.');
    }
    const before = this.effective(
      item,
      'name' in item ? item.parentFolderId : item.folderId,
    ).projectId;
    if ('name' in item) item.parentFolderId = parentId;
    else item.folderId = parentId;
    others.splice(at, 0, item);
    others.forEach((other, index) => {
      if (other.position !== index || other === item) {
        other.position = index;
        other.version = String(this.next());
      }
    });
    const after = this.effective(item, parentId).projectId;
    return jsonResponse({
      id: item.id,
      effectiveChangedCount: before === after ? 0 : 1,
    });
  }

  private readAssociation(
    owner: string,
    body: Record<string, unknown>,
  ): { mode: Mode; projectId: string | null } | Response {
    const value = (body.projectAssociation ?? { mode: 'inherit' }) as {
      mode: Mode;
      projectId?: string | null;
    };
    if (
      value.mode === 'project' &&
      !this.projects().some(
        (project) =>
          project.id === value.projectId && project.ownerId === owner,
      )
    ) {
      return invalid(
        'projectAssociation.projectId',
        'Choose one of your projects.',
      );
    }
    return {
      mode: value.mode,
      projectId: value.mode === 'project' ? value.projectId! : null,
    };
  }

  handle(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown> | FormData,
  ): Response {
    const [, , , module, id, action, child] = url.pathname.split('/');
    const json = body instanceof FormData ? {} : body;
    if (module === 'note-folders') {
      return this.handleFolders(owner, method, json, id, action);
    }

    if (id === 'tree') {
      const order = (a: Item, b: Item) => a.position - b.position;
      return jsonResponse({
        folders: this.folders
          .filter((folder) => folder.ownerId === owner)
          .sort(order)
          .map((folder) => this.folderResponse(folder)),
        notes: this.notes
          .filter((note) => note.ownerId === owner)
          .sort(order)
          .map((note) => this.summary(note)),
      });
    }
    if (id === 'search') return this.search(owner, url);

    if (!id && method === 'POST') {
      const title = String(json.title ?? '').trim();
      if (!title) return invalid('title', 'Enter a title.');
      const association = this.readAssociation(owner, json);
      if (association instanceof Response) return association;
      const note = this.addNote(owner, {
        title,
        folderId: (json.folderId as string | null) ?? null,
        content: { type: 'doc', content: [{ type: 'paragraph' }] },
        ...association,
      });
      return jsonResponse(this.noteResponse(note), { status: 201 });
    }

    const note = this.notes.find(
      (candidate) => candidate.id === id && candidate.ownerId === owner,
    );
    if (!note) return notFound();

    if (action === 'attachments') {
      if (method === 'POST') {
        const file = (body as FormData).get('file') as File;
        const image = /\.(png|jpe?g|gif|webp)$/i.test(file.name);
        const attachment: FakeAttachment = {
          id: this.id(),
          fileName: file.name,
          kind: image ? 'image' : 'file',
          contentType: image ? 'image/png' : 'application/pdf',
          sizeBytes: file.size,
          createdUtc: this.stamp(),
        };
        note.attachments.push(attachment);
        return jsonResponse(
          { ...attachment, referenced: false },
          { status: 201 },
        );
      }
      const at = note.attachments.findIndex((item) => item.id === child);
      if (at < 0) return notFound();
      note.attachments.splice(at, 1);
      return noContent();
    }
    if (action === 'move') {
      const target = (json.folderId as string | null) ?? null;
      return this.move(
        owner,
        note,
        target,
        (json.position as number | null) ?? null,
      );
    }
    if (method === 'GET') return jsonResponse(this.noteResponse(note));
    if (method === 'DELETE') {
      this.notes = this.notes.filter((other) => other !== note);
      return noContent();
    }

    const title = String(json.title ?? '').trim();
    if (!title) return invalid('title', 'Enter a title.');
    if (json.version !== note.version) return conflict();
    const association = this.readAssociation(owner, json);
    if (association instanceof Response) return association;
    const content = json.content as Doc;
    const held = new Set(note.attachments.map((item) => item.id));
    if ([...referenced(content)].some((entry) => !held.has(entry))) {
      return conflict('attachment_missing');
    }
    Object.assign(note, { title, content, ...association });
    this.touch(note);
    const saved = this.summary(note);
    return jsonResponse({
      title: saved.title,
      version: saved.version,
      updatedUtc: saved.updatedUtc,
      projectAssociation: saved.projectAssociation,
    });
  }

  private search(owner: string, url: URL): Response {
    const query = (url.searchParams.get('q') ?? '').trim();
    const needle = query.toLowerCase();
    const hits = this.notes
      .filter((note) => note.ownerId === owner)
      .filter(
        (note) =>
          needle &&
          (note.title.toLowerCase().includes(needle) ||
            textOf(note.content).toLowerCase().includes(needle)),
      )
      .sort((a, b) => a.title.localeCompare(b.title));
    return jsonResponse({
      items: hits.map((note) => ({
        id: note.id,
        title: note.title,
        folderPath: this.path(note.folderId),
        snippet: textOf(note.content).slice(0, 160),
        updatedUtc: note.updatedUtc,
      })),
      page: 1,
      pageSize: 200,
      totalCount: hits.length,
    });
  }

  private handleFolders(
    owner: string,
    method: string,
    body: Record<string, unknown>,
    id?: string,
    action?: string,
  ): Response {
    const name = String(body.name ?? '').trim();
    if (!id) {
      if (!name) return invalid('name', 'Enter a name.');
      const association = this.readAssociation(owner, body);
      if (association instanceof Response) return association;
      const folder = this.addFolder(owner, {
        name,
        parentFolderId: (body.parentFolderId as string | null) ?? null,
        ...association,
      });
      return jsonResponse(this.folderResponse(folder), { status: 201 });
    }
    const folder = this.folders.find(
      (candidate) => candidate.id === id && candidate.ownerId === owner,
    );
    if (!folder) return notFound();

    if (action === 'move') {
      const target = (body.parentFolderId as string | null) ?? null;
      if (target && this.subtree(folder.id).includes(target)) {
        return invalid(
          'parentFolderId',
          'A folder cannot be moved into itself or into one of its own subfolders.',
        );
      }
      return this.move(
        owner,
        folder,
        target,
        (body.position as number | null) ?? null,
      );
    }
    const inside = this.subtree(folder.id);
    const notes = this.notes.filter(
      (note) => note.folderId && inside.includes(note.folderId),
    );
    const files = notes.flatMap((note) => note.attachments);
    const summary = {
      folderCount: inside.length - 1,
      noteCount: notes.length,
      attachmentCount: files.length,
      attachmentBytes: files.reduce((sum, file) => sum + file.sizeBytes, 0),
    };
    if (action === 'deletion-summary') return jsonResponse(summary);
    if (method === 'DELETE') {
      this.folders = this.folders.filter((item) => !inside.includes(item.id));
      this.notes = this.notes.filter((note) => !notes.includes(note));
      return jsonResponse(summary);
    }
    if (!name) return invalid('name', 'Enter a name.');
    if (body.version !== folder.version) return conflict();
    const association = this.readAssociation(owner, body);
    if (association instanceof Response) return association;
    Object.assign(folder, { name, ...association });
    this.touch(folder);
    return jsonResponse(this.folderResponse(folder));
  }
}
