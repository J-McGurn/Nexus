import { useEffect, useState, type FormEvent } from 'react';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { RadioGroup } from '../../shared/ui/RadioGroup';
import { SelectField } from '../../shared/ui/SelectField';
import { listProjectOptions, type Project } from '../projects/api';
import {
  getDeletionSummary,
  getNote,
  sizeText,
  type AssociationInput,
  type AssociationMode,
  type FolderDeletion,
} from './api';
import { moveDestinations, type TreeItem, type TreeModel } from './treeModel';

const message = (error: unknown) =>
  error instanceof Error ? error.message : 'Something went wrong.';

const plural = (count: number, one: string, many = `${one}s`) =>
  `${count} ${count === 1 ? one : many}`;

/** The keyboard way to move an item: a list of the places it can go. */
export function MoveDialog({
  model,
  item,
  onMove,
  onClose,
}: {
  model: TreeModel;
  item: TreeItem;
  onMove: (parentId: string | null) => void;
  onClose: () => void;
}) {
  const [target, setTarget] = useState('');
  const destinations = moveDestinations(model, item.id);

  function submit(event: FormEvent) {
    event.preventDefault();
    onMove(target === '' ? null : target);
  }

  return (
    <Dialog open onClose={onClose} title={`Move “${item.name}”`}>
      <form onSubmit={submit}>
        <fieldset className="note-destinations">
          <legend>Move to</legend>
          {[{ id: '', name: 'Top level', depth: 0 }]
            .concat(
              destinations.map((entry) => ({
                id: entry.item.id,
                name: entry.item.name,
                depth: entry.depth + 1,
              })),
            )
            .map((entry) => (
              <label
                key={entry.id}
                style={{ paddingLeft: `${Math.min(entry.depth, 8)}rem` }}
              >
                <input
                  type="radio"
                  name="destination"
                  value={entry.id}
                  checked={target === entry.id}
                  onChange={() => setTarget(entry.id)}
                />
                {entry.name}
              </label>
            ))}
        </fieldset>
        <div className="dialog-actions">
          <Button variant="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit">Move</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Chooses the project of a folder or note: inherited, one project, or none. */
export function AssociationDialog({
  model,
  item,
  onSave,
  onClose,
}: {
  model: TreeModel;
  item: TreeItem;
  onSave: (association: AssociationInput) => Promise<void>;
  onClose: () => void;
}) {
  const [mode, setMode] = useState<AssociationMode>(item.association.mode);
  const [projectId, setProjectId] = useState(item.association.projectId ?? '');
  const [projects, setProjects] = useState<Project[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [pending, setPending] = useState(false);
  const kind = item.kind === 'folder' ? 'folder' : 'note';

  useEffect(() => {
    const controller = new AbortController();
    listProjectOptions(controller.signal).then(
      (page) => {
        if (!controller.signal.aborted) setProjects(page.items);
      },
      (failure: unknown) => {
        if (!controller.signal.aborted) setError(message(failure));
      },
    );
    return () => controller.abort();
  }, []);

  const parent = item.parentId ? model.byId.get(item.parentId) : undefined;
  const above = parent?.association.effective.projectName;
  const inheritLabel = parent
    ? `Inherit from folder (currently: ${above ?? 'no project'})`
    : 'Inherit from the top level (no project)';

  // The current project is offered even if the list did not reach it.
  const options = [...(projects ?? [])];
  const { association } = item;
  if (
    association.projectId &&
    !options.some((project) => project.id === association.projectId)
  ) {
    options.push({
      id: association.projectId,
      name: association.projectName ?? 'Current project',
      status: association.projectArchived ? 'archived' : 'active',
    } as Project);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const chosen = mode === 'project' ? projectId || options[0]?.id : null;
    if (mode === 'project' && !chosen) {
      setError('Create a project first.');
      return;
    }
    setPending(true);
    setError(null);
    try {
      await onSave({ mode, projectId: chosen ?? null });
      onClose();
    } catch (failure) {
      setError(message(failure));
      setPending(false);
    }
  }

  return (
    <Dialog open onClose={onClose} title={`Project for “${item.name}”`}>
      <form onSubmit={(event) => void submit(event)}>
        <RadioGroup
          legend="Project association"
          value={mode}
          onChange={setMode}
          options={[
            { value: 'inherit', label: inheritLabel },
            { value: 'project', label: 'A project' },
            {
              value: 'none',
              label: 'No project',
              hint: `No project applies to this ${kind}, whatever its folders say.`,
            },
          ]}
        />
        {mode === 'project' &&
          (projects === null && !error ? (
            <LoadingState label="Loading projects…" />
          ) : (
            <SelectField
              label="Project"
              value={projectId || (options[0]?.id ?? '')}
              onChange={(event) => setProjectId(event.target.value)}
            >
              {options.map((project) => (
                <option key={project.id} value={project.id}>
                  {project.name}
                  {project.status === 'archived' ? ' (archived)' : ''}
                </option>
              ))}
            </SelectField>
          ))}
        {kind === 'folder' && (
          <p className="muted">
            Notes and folders inside inherit this unless they set their own.
          </p>
        )}
        {error && <FormAlert>{error}</FormAlert>}
        <div className="dialog-actions">
          <Button variant="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button
            type="submit"
            disabled={
              pending || (mode === 'project' && projects === null && !error)
            }
          >
            {pending ? 'Saving…' : 'Save'}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

export function DeleteNoteDialog({
  item,
  onConfirm,
  onClose,
}: {
  item: TreeItem;
  onConfirm: () => Promise<void>;
  onClose: () => void;
}) {
  const [attachments, setAttachments] = useState<number | null>(null);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    getNote(item.id, controller.signal).then(
      (note) => {
        if (!controller.signal.aborted) {
          setAttachments(note.attachments.length);
        }
      },
      // The count is left out. Deleting reports its own failure.
      () => {},
    );
    return () => controller.abort();
  }, [item.id]);

  async function confirm() {
    setPending(true);
    setError(null);
    try {
      await onConfirm();
    } catch (failure) {
      setError(`The note was not deleted. ${message(failure)}`);
      setPending(false);
    }
  }

  return (
    <ConfirmDialog
      open
      title={`Delete “${item.name}”?`}
      confirmLabel="Delete note"
      pendingLabel="Deleting…"
      pending={pending}
      error={error}
      onConfirm={() => void confirm()}
      onCancel={onClose}
    >
      <p>
        This permanently deletes the note
        {attachments
          ? ` and its ${plural(attachments, 'attachment')}`
          : ' and any attachments'}
        . It cannot be undone.
      </p>
    </ConfirmDialog>
  );
}

export function DeleteFolderDialog({
  item,
  openTabs,
  unsavedTabs,
  onConfirm,
  onClose,
}: {
  item: TreeItem;
  openTabs: number;
  unsavedTabs: number;
  onConfirm: () => Promise<void>;
  onClose: () => void;
}) {
  const [summary, setSummary] = useState<FolderDeletion | null>(null);
  const [countError, setCountError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let current = true;
    getDeletionSummary(item.id).then(
      (value) => {
        if (current) setSummary(value);
      },
      (failure: unknown) => {
        if (current) setCountError(message(failure));
      },
    );
    return () => {
      current = false;
    };
  }, [item.id, attempt]);

  async function confirm() {
    setPending(true);
    setError(null);
    try {
      await onConfirm();
    } catch (failure) {
      setError(`The folder was not deleted. ${message(failure)}`);
      setPending(false);
    }
  }

  return (
    <ConfirmDialog
      open
      title={`Delete “${item.name}”?`}
      confirmLabel="Delete folder"
      pendingLabel="Deleting…"
      pending={pending}
      // Nothing is deleted before the user has seen what would be.
      disabled={summary === null}
      error={error}
      onConfirm={() => void confirm()}
      onCancel={onClose}
    >
      <p>
        This permanently deletes the folder <strong>{item.name}</strong> and
        everything inside it, at every level. It cannot be undone.
      </p>
      {summary ? (
        <ul>
          <li>{plural(summary.folderCount, 'nested folder')}</li>
          <li>{plural(summary.noteCount, 'note')}</li>
          <li>
            {plural(summary.attachmentCount, 'attachment')}
            {summary.attachmentCount > 0 &&
              ` (${sizeText(summary.attachmentBytes)})`}
          </li>
        </ul>
      ) : countError ? (
        <FormAlert>
          <p>What is inside could not be counted. {countError}</p>
          <Button
            variant="quiet"
            onClick={() => {
              setCountError(null);
              setAttempt((current) => current + 1);
            }}
          >
            Try again
          </Button>
        </FormAlert>
      ) : (
        <LoadingState label="Counting what is inside…" />
      )}
      {openTabs > 0 && (
        <p>
          {plural(openTabs, 'open tab')} will be closed.
          {unsavedTabs > 0 &&
            ` ${plural(unsavedTabs, 'note has', 'notes have')} unsaved changes, which will be lost.`}
        </p>
      )}
    </ConfirmDialog>
  );
}
