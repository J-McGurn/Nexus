# ADR-0005: Note content, the folder tree and project association

- **Status:** Accepted
- **Date:** 2026-12-22

## Context

Notes are rich text kept in folders that nest to any depth, with folders and notes in one user-chosen order. A folder or note can belong to a project, directly or through a folder above it. Text is saved automatically while the user types. The choices have to fit the module conventions of [ADR-0003](0003-module-conventions.md): no raw SQL on owned data, ownership named in every query, composite foreign keys between owned records, and `xmin` as the concurrency token.

## Decision

**Content**

- The editor is Tiptap, on ProseMirror, using only its MIT-licensed packages.
- A note's content is the editor's JSON document, in a `jsonb` column. No HTML or Markdown is stored, and the server never produces HTML from it.
- Every save is checked against an allow-list of nodes, marks and attributes, with limits on size, depth and table dimensions. Anything unknown is refused, not ignored.
- The plain text used for search is derived from the document by the server, and stored beside it.

**Tree**

- Folders are an adjacency list (`ParentFolderId`). Folders and notes with the same parent share one integer order. A tie is settled by kind (folders first) and then identifier.
- Walks of the tree are made in memory, over the owner's folders read in one query.
- A change to the tree (creating inside a folder, moving, deleting a folder) runs in a serializable transaction and is retried if it loses a race. This is what stops two moves, each valid on its own, from putting two folders inside each other.
- Deleting a folder is one statement, and the database cascades it to folders, notes and attachments.

**Project association**

- Each folder and note holds one state: **Inherit**, **Project** or **None**. A project is named only in the Project state.
- The effective project is computed when it is read, from the nearest explicit state on the way to the root. Nothing is copied to the items below a folder.
- Deleting a project sets every state that named it to **None**. The Projects module asks the Notes module to do this, in the same transaction, and the foreign keys to projects are `ON DELETE RESTRICT`.

**Saving**

- A save replaces title, content and project state, and carries the note's `version`. A stale one is refused.
- Moves take no version, as in ADR-0003. Because a move also changes a note's version, the client that is refused reads the note again, and sends its change over the new version only when the title and content there are the ones it started from. Otherwise the user chooses.

## Alternatives considered

- **HTML as the stored form:** rejected. A sanitiser over HTML is harder to make safe than an allow-list over a known structure, and the text would drift on each round trip.
- **Markdown:** rejected. It cannot hold alignment, image widths or the file blocks.
- **Recursive queries for the tree:** rejected. They need raw SQL, which the architecture guard forbids on owned data.
- **Copying the inherited project onto every descendant:** rejected. Each move or folder change would rewrite many rows, and a missed update would leave a stale association.
- **A separate version that only content changes:** rejected. It is a column the application must maintain on every write, which ADR-0003 rejected.

## Consequences

- A new editor feature needs a change to the server's allow-list, or saves that use it are refused.
- Reading the tree or one note reads all of the owner's folders. This is proportionate for one person's notes, and grows with the number of folders.
- Two tree changes at once can make one of them run again, or answer `409` after repeated losses.
- Another module that deletes records which notes refer to must call the Notes service, as Projects does.
