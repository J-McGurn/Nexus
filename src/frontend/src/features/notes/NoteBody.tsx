import type { Editor } from '@tiptap/core';
import { GapCursor } from '@tiptap/pm/gapcursor';
import { NodeSelection, Selection, TextSelection } from '@tiptap/pm/state';
import { EditorContent, useEditor, useEditorState } from '@tiptap/react';
import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type ChangeEvent,
  type ReactNode,
} from 'react';
import { ApiError } from '../../shared/api/http';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import {
  acceptedExtensions,
  deleteAttachment,
  imageExtensions,
  maxFileBytes,
  maxImageBytes,
  sizeText,
  uploadAttachment,
  type Attachment,
} from './api';
import { AttachmentDetails, AttachmentLinks } from './AttachmentItem';
import { isFileNode, referencedIds } from './content';
import { FilesContext, type FilesContextValue } from './editor/filesContext';
import { isAllowedLink } from './editor/links';
import { LinkDialog } from './editor/LinkDialog';
import { NoteToolbar } from './editor/NoteToolbar';
import { maxTableColumns, maxTableRows, noteExtensions } from './editor/schema';
import type { NoteSession, SessionState } from './noteSession';

interface Upload {
  key: number;
  name: string;
  error: string | null;
}

const extensionOf = (name: string) =>
  name.slice(name.lastIndexOf('.')).toLowerCase();

/** What is wrong with a file before it is sent. The server checks it again, and by its content. */
function refusal(file: File): string | null {
  const extension = extensionOf(file.name);
  if (!acceptedExtensions.includes(extension)) {
    return `This type of file is not accepted. Accepted: ${acceptedExtensions.join(', ')}.`;
  }
  const image = imageExtensions.includes(extension);
  const limit = image ? maxImageBytes : maxFileBytes;
  if (file.size > limit) {
    return `${image ? 'An image' : 'A file'} can be at most ${sizeText(limit)}.`;
  }
  return file.size === 0 ? 'The file is empty.' : null;
}

/** Puts a block for a file at the caret, and leaves the caret after it, ready to type. */
function insertFile(editor: Editor, type: 'image' | 'attachment', id: string) {
  editor.commands.command(({ tr, state }) => {
    const node = state.schema.nodes[type]!.create({ attachmentId: id });
    const { selection } = tr;
    let at: number | null = null;
    // A file does not go inside a table: it goes after it.
    for (let depth = selection.$from.depth; depth > 0; depth -= 1) {
      if (selection.$from.node(depth).type.name === 'table') {
        at = selection.$from.after(depth);
        break;
      }
    }
    if (at === null && selection instanceof NodeSelection) at = selection.to;
    if (at === null) tr.replaceSelectionWith(node);
    else tr.insert(at, node);

    // Find the block just put in, and place the caret after it.
    let end = -1;
    tr.doc.descendants((child, position) => {
      if (child === node) end = position + child.nodeSize;
    });
    if (end >= 0) {
      const next = tr.doc.resolve(end).nodeAfter;
      if (!next?.isTextblock) {
        tr.insert(end, state.schema.nodes.paragraph!.create());
      }
      tr.setSelection(TextSelection.create(tr.doc, end + 1));
    }
    tr.scrollIntoView();
    return true;
  });
}

/** Takes every block that shows one of these files out of the text. It cannot be undone, as the files are gone. */
function removeFileNodes(editor: Editor, id: string) {
  editor.commands.command(({ tr, state }) => {
    const found: { from: number; to: number }[] = [];
    state.doc.descendants((node, position) => {
      if (isFileNode(node.type.name) && node.attrs.attachmentId === id) {
        found.push({ from: position, to: position + node.nodeSize });
      }
    });
    for (const range of found.reverse()) tr.delete(range.from, range.to);
    tr.setMeta('addToHistory', false);
    return true;
  });
}

/** What the editor calls back into, for keys, pastes and drops. */
class EditorCallbacks {
  addFiles: (files: File[], asBlocks: boolean) => void = () => {};
  editLink: () => void = () => {};

  update(addFiles: EditorCallbacks['addFiles'], editLink: () => void) {
    this.addFiles = addFiles;
    this.editLink = editLink;
  }
}

interface NoteBodyProps {
  session: NoteSession;
  state: SessionState;
  readOnly: boolean;
  /** Given the editor, so that the title field can move the caret into the text. */
  onEditor: (editor: Editor | null) => void;
  /** The title and what goes with it, shown between the toolbar and the text. */
  children: ReactNode;
}

/**
 * The text of one note: the toolbar, the editor and the files. The parent makes a new one when the content is replaced
 * from outside, so that the editor's undo history never reaches across versions.
 */
export function NoteBody({
  session,
  state,
  readOnly,
  onEditor,
  children,
}: NoteBodyProps) {
  const [uploads, setUploads] = useState<Upload[]>([]);
  const [linkHref, setLinkHref] = useState<string | null>(null);
  const [removing, setRemoving] = useState<Attachment | null>(null);
  const [removePending, setRemovePending] = useState(false);
  const [removeError, setRemoveError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  // A deleted file is gone from the page, so that is only spoken.
  const [deleted, setDeleted] = useState('');
  const imageInput = useRef<HTMLInputElement>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const nextUpload = useRef(0);
  // The editor is made once, and what it calls is kept up to date here.
  const [callbacks] = useState(() => new EditorCallbacks());

  const extensions = useMemo(
    () =>
      noteExtensions({
        holds: (id) =>
          session.getState().attachments.some((item) => item.id === id),
        onForeignFiles: () =>
          setNotice(
            'A file from another note was left out. A note shows only its own files.',
          ),
        onTableTooLarge: () =>
          setNotice(
            `That was left out. A table can have at most ${maxTableRows} rows and ${maxTableColumns} columns.`,
          ),
        onEditLink: () => callbacks.editLink(),
      }),
    [session, callbacks],
  );

  const editor = useEditor({
    extensions,
    content: session.getState().content,
    editable: !readOnly,
    shouldRerenderOnTransaction: false,
    editorProps: {
      attributes: {
        class: 'note-content',
        role: 'textbox',
        'aria-multiline': 'true',
        'aria-label': 'Note content',
      },
      handlePaste: (_view, event) => {
        const data = event.clipboardData;
        // A copied picture has no text. Text copied from a document may also carry a picture of itself.
        if (!data?.files.length || data.getData('text/plain')) return false;
        callbacks.addFiles([...data.files], false);
        return true;
      },
      handleDrop: (_view, event, _slice, moved) => {
        const files = event.dataTransfer?.files;
        if (moved || !files?.length) return false;
        event.preventDefault();
        callbacks.addFiles([...files], false);
        return true;
      },
      handleClick: (_view, _position, event) => {
        // A click places the caret. With Ctrl or Command it follows the link.
        if (!event.ctrlKey && !event.metaKey) return false;
        const link = (event.target as HTMLElement).closest('a[href]');
        const href = link?.getAttribute('href');
        if (!href || !isAllowedLink(href)) return false;
        window.open(href, '_blank', 'noopener,noreferrer');
        return true;
      },
    },
    // A file at the very start of a note would begin selected without showing it, and a click would then change
    // nothing, so its controls would never appear.
    onCreate: ({ editor: current }) => {
      const { doc, selection } = current.state;
      if (!(selection instanceof NodeSelection)) return;
      const start = doc.resolve(0);
      current.view.dispatch(
        current.state.tr.setSelection(
          Selection.findFrom(start, 1, true) ?? new GapCursor(start),
        ),
      );
    },
    onUpdate: ({ editor: current }) =>
      session.edit({ content: current.getJSON() }),
  });

  useEffect(() => {
    editor.setEditable(!readOnly, false);
  }, [editor, readOnly]);

  useEffect(() => {
    onEditor(editor);
    return () => onEditor(null);
  }, [editor, onEditor]);

  const empty = useEditorState({
    editor,
    selector: ({ editor: current }) => current.isEmpty,
  });

  async function addFiles(files: File[], asBlocks: boolean) {
    if (readOnly) return;
    setNotice(null);
    for (const file of files) {
      nextUpload.current += 1;
      const key = nextUpload.current;
      const problem = refusal(file);
      setUploads((current) => [
        ...current,
        { key, name: file.name, error: problem },
      ]);
      if (problem) continue;
      try {
        const attachment = await uploadAttachment(session.noteId, file);
        session.addAttachment(attachment);
        setUploads((current) => current.filter((item) => item.key !== key));
        if (!editor.isDestroyed) {
          insertFile(
            editor,
            attachment.kind === 'image' && !asBlocks ? 'image' : 'attachment',
            attachment.id,
          );
        }
      } catch (error) {
        const message =
          error instanceof ApiError
            ? (error.fieldErrors.file?.[0] ?? error.message)
            : 'The file could not be uploaded.';
        setUploads((current) =>
          current.map((item) =>
            item.key === key ? { ...item, error: message } : item,
          ),
        );
      }
    }
  }

  const editLink = () =>
    setLinkHref(String(editor.getAttributes('link').href ?? ''));

  useEffect(() => {
    callbacks.update(
      (files, asBlocks) => void addFiles(files, asBlocks),
      editLink,
    );
  });

  function chosen(asBlocks: boolean) {
    return (event: ChangeEvent<HTMLInputElement>) => {
      const files = [...(event.target.files ?? [])];
      event.target.value = '';
      void addFiles(files, asBlocks);
    };
  }

  function requestRemove(id: string) {
    const attachment = state.attachments.find((item) => item.id === id);
    if (attachment) {
      setRemoveError(null);
      setRemoving(attachment);
    }
  }

  async function confirmRemove() {
    if (!removing) return;
    setRemovePending(true);
    setRemoveError(null);
    try {
      await deleteAttachment(session.noteId, removing.id);
    } catch (error) {
      if (!(error instanceof ApiError && error.status === 404)) {
        setRemovePending(false);
        setRemoveError(
          error instanceof Error
            ? error.message
            : 'The file could not be deleted.',
        );
        return;
      }
    }
    session.removeAttachment(removing.id);
    removeFileNodes(editor, removing.id);
    setRemovePending(false);
    setRemoving(null);
    setDeleted(`Deleted ${removing.fileName}.`);
    void session.flush();
  }

  const files: FilesContextValue = {
    noteId: session.noteId,
    attachments: state.attachments,
    readOnly,
    requestRemove,
  };
  const used = referencedIds(state.content);

  return (
    <FilesContext value={files}>
      <NoteToolbar
        editor={editor}
        disabled={readOnly}
        onLink={editLink}
        onImage={() => imageInput.current?.click()}
        onFile={() => fileInput.current?.click()}
      />
      {children}
      <input
        ref={imageInput}
        type="file"
        hidden
        multiple
        accept={imageExtensions.join(',')}
        aria-label="Choose images"
        onChange={chosen(false)}
      />
      <input
        ref={fileInput}
        type="file"
        hidden
        multiple
        accept={acceptedExtensions.join(',')}
        aria-label="Choose files to attach"
        onChange={chosen(true)}
      />

      {uploads.length > 0 && (
        <ul className="note-uploads" aria-label="Uploads">
          {uploads.map((upload) => (
            <li key={upload.key}>
              {upload.error ? (
                <>
                  <span role="alert">
                    {upload.name} was not added. {upload.error}
                  </span>
                  <Button
                    variant="quiet"
                    onClick={() =>
                      setUploads((current) =>
                        current.filter((item) => item.key !== upload.key),
                      )
                    }
                  >
                    Dismiss
                  </Button>
                </>
              ) : (
                <span role="status">Uploading {upload.name}…</span>
              )}
            </li>
          ))}
        </ul>
      )}
      <p className="visually-hidden" role="status">
        {deleted}
      </p>
      {notice && (
        <p className="note-inline-notice" role="status">
          {notice}
        </p>
      )}

      <div className="note-scroll">
        <div
          className={empty ? 'note-editor note-editor--empty' : 'note-editor'}
        >
          <EditorContent editor={editor} />
        </div>
      </div>

      {state.attachments.length > 0 && (
        <details className="note-attachments">
          <summary>Attachments ({state.attachments.length})</summary>
          <ul aria-label="Attachments">
            {state.attachments.map((attachment) => (
              <li key={attachment.id}>
                <AttachmentDetails attachment={attachment} />
                {!used.has(attachment.id) && (
                  <span className="note-unused">
                    Not in the text. It is deleted after 24 hours.
                  </span>
                )}
                <span className="note-file-actions">
                  {!used.has(attachment.id) && !readOnly && (
                    <Button
                      variant="quiet"
                      aria-label={`Insert ${attachment.fileName} into the note`}
                      onClick={() =>
                        insertFile(
                          editor,
                          attachment.kind === 'image' ? 'image' : 'attachment',
                          attachment.id,
                        )
                      }
                    >
                      Insert
                    </Button>
                  )}
                  <AttachmentLinks
                    noteId={session.noteId}
                    attachment={attachment}
                  />
                  {!readOnly && (
                    <Button
                      variant="quiet"
                      aria-label={`Delete ${attachment.fileName}`}
                      onClick={() => requestRemove(attachment.id)}
                    >
                      Delete
                    </Button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        </details>
      )}

      {linkHref !== null && (
        <LinkDialog
          href={linkHref}
          onClose={() => setLinkHref(null)}
          onRemove={() => {
            editor.chain().focus().extendMarkRange('link').unsetLink().run();
            setLinkHref(null);
          }}
          onApply={(href) => {
            setLinkHref(null);
            if (editor.state.selection.empty && !editor.isActive('link')) {
              editor
                .chain()
                .focus()
                .insertContent({
                  type: 'text',
                  text: href,
                  marks: [{ type: 'link', attrs: { href } }],
                })
                .run();
            } else {
              editor
                .chain()
                .focus()
                .extendMarkRange('link')
                .setLink({ href })
                .run();
            }
          }}
        />
      )}
      <ConfirmDialog
        open={removing !== null}
        title={`Delete ${removing?.fileName ?? 'file'}?`}
        confirmLabel="Delete file"
        pendingLabel="Deleting…"
        pending={removePending}
        error={removeError}
        onConfirm={() => void confirmRemove()}
        onCancel={() => setRemoving(null)}
      >
        <p>
          The file is permanently deleted, and taken out of the note's text.
          This cannot be undone.
        </p>
      </ConfirmDialog>
    </FilesContext>
  );
}
