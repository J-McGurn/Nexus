# ADR-0006: Storage and handling of note attachments

- **Status:** Accepted
- **Date:** 2026-12-22

## Context

Notes hold images in their text and other files beside it. Files must be private to their owner, deleted with the note or folder that holds them, and covered by the existing backup and restore procedure. Uploaded content is untrusted.

## Decision

**Storage**

- File bytes are stored in PostgreSQL, as `bytea` in a table of their own (`NoteAttachmentContents`), apart from the details (`NoteAttachments`). Nothing is written to a directory, and no object storage is used.

**Acceptance**

- Accepted: PNG, JPEG, GIF and WebP images; PDF, DOCX, XLSX, PPTX, TXT, CSV and Markdown files. SVG, executables, archives, legacy and macro-enabled Office formats are refused.
- The extension must be accepted and the content must match it, checked by signature, and for Office files by the parts in the container. The content type stored and served is the server's, never the browser's.
- An image is at most 10 MB and another file 25 MB. There is no limit for one note. All of one account's files together are at most 1 GB. The limits are configuration.
- Uploads are limited per user (60 a minute), and each body is limited before it is read.

**Serving**

- Every read checks the owner and the note. Responses carry `nosniff`, a `Content-Security-Policy` of `default-src 'none'; sandbox` and `Cache-Control: no-store`. Images are sent to be shown, everything else to be saved.

**Removal**

- Removing a file in the application deletes its bytes at once.
- A file that the saved text no longer refers to, because an edit dropped it, is kept for 24 hours so that the edit can be undone, and deleted on a later save or upload by the same user.

## Alternatives considered

- **Files on disk:** rejected. Writes and deletes would have to be kept in step with the database, and the backup procedure would have to change.
- **Object storage:** rejected. It is a paid service and new infrastructure.
- **Deleting a file as soon as the text drops it:** rejected. An accidental deletion that autosave had already stored could not be undone.
- **Keeping dropped files until removed by hand:** rejected. They would pile up unseen.

## Consequences

- Backups and restores grow with the attachments, and need no other change.
- A file is held in memory while it is uploaded or downloaded, which the size limits keep acceptable.
- Uploaded files are **not** scanned for malware. They are never run or rendered as part of NEXUS, but a downloaded file is only as safe as its source.
- A file that was dropped from a note is deleted only when its owner next saves or uploads something, so it can outlive the 24 hours.
