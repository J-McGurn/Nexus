import { useEffect, useRef, useState, type FormEvent } from 'react';
import { toFormFailure } from '../../shared/api/formErrors';
import type { Paged } from '../../shared/api/paging';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDateTime } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { Pagination } from '../../shared/ui/Pagination';
import { Tabs } from '../../shared/ui/Tabs';
import { TextArea } from '../../shared/ui/TextArea';
import {
  addComment,
  deleteComment,
  editComment,
  getComments,
  getFeed,
  getHistory,
  type Comment,
  type FeedEntry,
} from './api';
import { HistoryText } from './historyText';

type View = 'all' | 'comments' | 'activity';

const views = [
  { id: 'all', label: 'All' },
  { id: 'comments', label: 'Comments' },
  { id: 'activity', label: 'Activity' },
] as const;

const emptyTitles: Record<View, string> = {
  all: 'Nothing here yet',
  comments: 'No comments yet',
  activity: 'No activity yet',
};

async function load(
  view: View,
  taskId: string,
  page: number,
  signal: AbortSignal,
): Promise<Paged<FeedEntry>> {
  if (view === 'all') return getFeed(taskId, page, signal);
  if (view === 'comments') {
    const result = await getComments(taskId, page, signal);
    return {
      ...result,
      items: result.items.map((comment) => ({ type: 'comment', comment })),
    };
  }
  const result = await getHistory(taskId, page, signal);
  return {
    ...result,
    items: result.items.map((change) => ({ type: 'change', change })),
  };
}

/** A task's comments and history, on three tabs. */
export function TaskActivity({
  taskId,
  changed,
}: {
  taskId: string;
  /** Differs whenever the task has changed, so that the history is read again. */
  changed: string;
}) {
  const [view, setView] = useState<View>('all');

  return (
    <section className="task-section" aria-labelledby="activity-title">
      <h2 id="activity-title">Comments and activity</h2>
      <Tabs
        label="Comments and activity"
        tabs={views}
        selected={view}
        onSelect={setView}
      >
        <Entries key={view} view={view} taskId={taskId} changed={changed} />
      </Tabs>
    </section>
  );
}

function Entries({
  view,
  taskId,
  changed,
}: {
  view: View;
  taskId: string;
  changed: string;
}) {
  const [page, setPage] = useState(1);
  const [announcement, setAnnouncement] = useState('');
  const list = useRef<HTMLDivElement>(null);
  const entries = useApiResource(
    `${view} ${taskId} ${page} ${changed}`,
    (signal) => load(view, taskId, page, signal),
  );
  // While the history is read again after a change, the previous entries stay on screen.
  const shown =
    entries.state.kind === 'success' ? entries.state.value : entries.lastValue;

  function commentsChanged(message: string) {
    setAnnouncement(message);
    entries.refresh();
  }

  return (
    <div ref={list} tabIndex={-1} className="results">
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      {view !== 'activity' && (
        <NewComment
          taskId={taskId}
          onAdded={() => {
            setPage(1);
            commentsChanged('Comment added.');
          }}
        />
      )}
      {entries.state.kind === 'error' && (
        <FormAlert>
          <p>{entries.state.message}</p>
          <Button variant="quiet" onClick={entries.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {!shown && entries.state.kind === 'loading' && (
        <LoadingState label="Loading activity…" />
      )}
      {shown && shown.items.length === 0 && (
        <EmptyState title={emptyTitles[view]} icon="empty" />
      )}
      {shown && shown.items.length > 0 && (
        <ul
          className="feed"
          aria-label={views.find((v) => v.id === view)!.label}
        >
          {shown.items.map((entry) =>
            entry.type === 'comment' ? (
              <CommentItem
                key={entry.comment.id}
                taskId={taskId}
                comment={entry.comment}
                labelled={view === 'all'}
                onChanged={commentsChanged}
                onDeleted={() => {
                  // The item and its buttons are going, so the focus moves to the list.
                  list.current?.focus();
                  commentsChanged('Comment deleted.');
                }}
              />
            ) : (
              <li key={entry.change.id}>
                <p className="feed-meta">
                  {formatDateTime(entry.change.occurredUtc)}
                  {view === 'all' && ' · Change'}
                </p>
                <HistoryText entry={entry.change} />
              </li>
            ),
          )}
        </ul>
      )}
      {shown && (
        <Pagination
          page={page}
          pageSize={shown.pageSize}
          totalCount={shown.totalCount}
          onChange={setPage}
        />
      )}
    </div>
  );
}

function checkText(text: string): string | undefined {
  if (text.trim() === '') return 'Enter a comment.';
  if (text.trim().length > 4000) {
    return 'The comment must be at most 4000 characters.';
  }
  return undefined;
}

function NewComment({
  taskId,
  onAdded,
}: {
  taskId: string;
  onAdded: () => void;
}) {
  const [text, setText] = useState('');
  const [error, setError] = useState<string>();
  const [problem, setProblem] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    const invalid = checkText(text);
    setError(invalid);
    setProblem(null);
    if (invalid) {
      event.currentTarget.querySelector('textarea')?.focus();
      return;
    }
    setPending(true);
    try {
      await addComment(taskId, text);
      setText('');
      onAdded();
    } catch (failure) {
      const described = toFormFailure(failure, ['text']);
      setError(described.fields.text);
      setProblem(described.form);
    }
    setPending(false);
  }

  return (
    <form noValidate onSubmit={submit} aria-busy={pending}>
      {problem && <FormAlert>{problem}</FormAlert>}
      <TextArea
        label="Add a comment"
        rows={2}
        value={text}
        error={error}
        onChange={(event) => setText(event.target.value)}
      />
      <Button type="submit" variant="quiet" aria-disabled={pending}>
        Add comment
      </Button>
    </form>
  );
}

function CommentItem({
  taskId,
  comment,
  labelled,
  onChanged,
  onDeleted,
}: {
  taskId: string;
  comment: Comment;
  /** Whether to say that this is a comment, where changes are listed with it. */
  labelled: boolean;
  onChanged: (message: string) => void;
  onDeleted: () => void;
}) {
  const [draft, setDraft] = useState<string | null>(null);
  const [error, setError] = useState<string>();
  const [problem, setProblem] = useState<string | null>(null);
  const [pending, setPending] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleteProblem, setDeleteProblem] = useState<string | null>(null);
  const editButton = useRef<HTMLButtonElement>(null);
  const editField = useRef<HTMLTextAreaElement>(null);
  const editing = draft !== null;
  const wasEditing = useRef(false);
  // Into the field when editing starts, and back to the Edit button when it ends.
  useEffect(() => {
    if (editing) editField.current?.focus();
    else if (wasEditing.current) editButton.current?.focus();
    wasEditing.current = editing;
  }, [editing]);
  const when = formatDateTime(comment.createdUtc);

  function stopEditing() {
    setDraft(null);
    setError(undefined);
    setProblem(null);
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending || draft === null) return;
    const invalid = checkText(draft);
    setError(invalid);
    if (invalid) return;
    setPending(true);
    setProblem(null);
    try {
      await editComment(taskId, comment, draft);
      stopEditing();
      onChanged('Comment saved.');
    } catch (failure) {
      const described = toFormFailure(failure, ['text']);
      setError(described.fields.text);
      if (described.conflict) {
        setProblem(
          'This comment was changed elsewhere. Cancel to see it as it is now.',
        );
        onChanged('');
      } else {
        setProblem(described.form);
      }
    }
    setPending(false);
  }

  async function remove() {
    setPending(true);
    setDeleteProblem(null);
    try {
      await deleteComment(taskId, comment.id);
      setConfirming(false);
      onDeleted();
    } catch (failure) {
      setDeleteProblem(
        `The comment could not be deleted. ${failure instanceof Error ? failure.message : ''}`,
      );
    }
    setPending(false);
  }

  return (
    <li>
      <p className="feed-meta">
        {when}
        {labelled && ' · Comment'}
        {comment.editedUtc && ` · edited ${formatDateTime(comment.editedUtc)}`}
      </p>
      {draft === null ? (
        <>
          <p className="feed-text">{comment.text}</p>
          <div className="comment-actions">
            <Button
              ref={editButton}
              variant="quiet"
              aria-label={`Edit comment from ${when}`}
              onClick={() => setDraft(comment.text)}
            >
              Edit
            </Button>
            <Button
              variant="quiet"
              aria-label={`Delete comment from ${when}`}
              onClick={() => setConfirming(true)}
            >
              Delete
            </Button>
          </div>
        </>
      ) : (
        <form noValidate onSubmit={save} aria-busy={pending}>
          {problem && <FormAlert>{problem}</FormAlert>}
          <TextArea
            ref={editField}
            label="Edit comment"
            value={draft}
            error={error}
            onChange={(event) => setDraft(event.target.value)}
          />
          <div className="comment-actions">
            <Button type="submit" aria-disabled={pending}>
              Save comment
            </Button>
            <Button variant="quiet" onClick={stopEditing}>
              Cancel
            </Button>
          </div>
        </form>
      )}
      <ConfirmDialog
        open={confirming}
        title="Delete this comment?"
        confirmLabel="Delete comment"
        pendingLabel="Deleting…"
        pending={pending}
        error={deleteProblem}
        onConfirm={() => void remove()}
        onCancel={() => {
          setConfirming(false);
          setDeleteProblem(null);
        }}
      >
        <p>This cannot be undone.</p>
      </ConfirmDialog>
    </li>
  );
}
