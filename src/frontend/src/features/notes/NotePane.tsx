import type { Editor } from '@tiptap/core';
import {
  useCallback,
  useEffect,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react';
import { formatDateTime } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { Icon } from '../../shared/ui/Icon';
import type { ProjectAssociation } from './api';
import { projectLabel } from './associationText';
import { plainText } from './content';
import { NoteBody } from './NoteBody';
import type { NoteSession } from './noteSession';
import { SaveStatus } from './SaveStatus';

interface NotePaneProps {
  session: NoteSession;
  /** The note's project as the server last worked it out. */
  association: ProjectAssociation | null;
  /** A new note starts with its title selected. */
  focusTitle: boolean;
  onTitleFocused: () => void;
  onProperties: () => void;
  onClose: () => void;
}

/** One open note: its formatting controls, its title, project and date, and its text. */
export function NotePane({
  session,
  association,
  focusTitle,
  onTitleFocused,
  onProperties,
  onClose,
}: NotePaneProps) {
  const state = useSyncExternalStore(session.subscribe, session.getState);
  const [confirmKeep, setConfirmKeep] = useState(false);
  const title = useRef<HTMLInputElement>(null);
  const editor = useRef<Editor | null>(null);
  const setEditor = useCallback((value: Editor | null) => {
    editor.current = value;
  }, []);

  useEffect(() => {
    if (!focusTitle) return;
    title.current?.focus();
    title.current?.select();
    onTitleFocused();
  }, [focusTitle, onTitleFocused]);

  const conflict = state.status === 'conflict';
  const gone = state.status === 'gone';
  const readOnly = conflict || gone || state.draft !== null;
  const missingTitle = state.title.trim() === '';
  const project = projectLabel(association);

  return (
    <>
      <NoteBody
        key={state.generation}
        session={session}
        state={state}
        readOnly={readOnly}
        onEditor={setEditor}
      >
        <div className="note-header">
          <div className="note-title-field">
            <input
              ref={title}
              className="note-title"
              aria-label="Note title"
              aria-invalid={missingTitle || undefined}
              aria-describedby={
                missingTitle ? `title-error-${session.noteId}` : undefined
              }
              value={state.title}
              maxLength={200}
              readOnly={readOnly}
              onChange={(event) => session.edit({ title: event.target.value })}
              onBlur={() => void session.flush()}
              onKeyDown={(event) => {
                if (event.key === 'Enter') {
                  event.preventDefault();
                  editor.current?.commands.focus('start');
                }
              }}
            />
            {missingTitle && (
              <p
                id={`title-error-${session.noteId}`}
                className="note-title-error"
              >
                Title is required
              </p>
            )}
          </div>
          <SaveStatus
            status={state.status}
            updatedUtc={state.updatedUtc}
            onRetry={() => session.retry()}
          />
          <button
            type="button"
            className="note-project"
            aria-label={`Project: ${project}`}
            title="Change project"
            onClick={onProperties}
            disabled={readOnly}
          >
            <Icon name="projects" />
            <span>{project}</span>
          </button>
        </div>
        <p className="note-created">
          <span className="visually-hidden">Created </span>
          {formatDateTime(state.createdUtc)}
        </p>

        {state.status === 'failed' && state.message && (
          <FormAlert>
            {state.message} Your changes are kept in this browser until they are
            saved.
          </FormAlert>
        )}
        {conflict && (
          <div className="note-panel note-panel--warning" role="alert">
            <p>
              <strong>This note changed in another window.</strong> Your unsaved
              text stays here until you choose.
            </p>
            <div className="note-panel-actions">
              <Button onClick={() => void session.reloadLatest()}>
                Reload the latest version
              </Button>
              <Button variant="quiet" onClick={() => setConfirmKeep(true)}>
                Keep my version…
              </Button>
            </div>
          </div>
        )}
        {state.draft && (
          <div className="note-panel note-panel--warning" role="alert">
            <p>
              <strong>Unsaved changes were found on this device.</strong>{' '}
              Restore them, or keep the saved note.
            </p>
            <details>
              <summary>Show the unsaved text</summary>
              <pre className="note-recovered">
                {state.draft.title}
                {'\n\n'}
                {plainText(state.draft.content)}
              </pre>
            </details>
            <div className="note-panel-actions">
              <Button onClick={() => session.restoreDraft()}>
                Restore unsaved changes
              </Button>
              <Button variant="quiet" onClick={() => session.discardDraft()}>
                Discard them
              </Button>
            </div>
          </div>
        )}
        {state.recovered !== null && (
          <div className="note-panel">
            <p>
              <strong>Recovered text.</strong> This is what you had before the
              latest version was loaded. Copy what you want to keep.
            </p>
            <pre className="note-recovered">{state.recovered}</pre>
            <div className="note-panel-actions">
              <Button
                variant="quiet"
                onClick={() => session.dismissRecovered()}
              >
                Dismiss
              </Button>
            </div>
          </div>
        )}
        {gone && (
          <div className="note-panel note-panel--warning" role="alert">
            <p>
              <strong>This note no longer exists.</strong> Copy any text you
              want to keep before closing it.
            </p>
            <div className="note-panel-actions">
              <Button variant="quiet" onClick={onClose}>
                Close tab
              </Button>
            </div>
          </div>
        )}
        {state.notice && (
          <p className="note-inline-notice" role="status">
            {state.notice}{' '}
            <Button variant="quiet" onClick={() => session.dismissNotice()}>
              Dismiss
            </Button>
          </p>
        )}
      </NoteBody>

      <ConfirmDialog
        open={confirmKeep}
        title="Replace the other version?"
        confirmLabel="Replace it with mine"
        pendingLabel="Saving…"
        pending={false}
        onConfirm={() => {
          setConfirmKeep(false);
          void session.keepMine();
        }}
        onCancel={() => setConfirmKeep(false)}
      >
        <p>
          The title and text saved in the other window are replaced with yours.
          That version cannot be recovered.
        </p>
      </ConfirmDialog>
    </>
  );
}
