import { useRef, useState, type FormEvent } from 'react';
import { toFormFailure, type FormFailure } from '../../shared/api/formErrors';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { TextArea } from '../../shared/ui/TextArea';
import { TextField } from '../../shared/ui/TextField';
import {
  createProject,
  getProject,
  suggestKeyPrefix,
  updateProject,
  type Project,
} from './api';

interface ProjectFormDialogProps {
  open: boolean;
  /** The project being edited. Without one, the form creates a project. */
  project?: Project;
  onClose: () => void;
  /** Told when the record turns out to have changed, so that the page behind can show it as it is now. */
  onConflict?: () => void;
  onSaved: (project: Project) => void;
}

export function ProjectFormDialog({
  open,
  project,
  onClose,
  onConflict,
  onSaved,
}: ProjectFormDialogProps) {
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title={project ? 'Edit project' : 'New project'}
    >
      {/* Rendered only while the dialog is open, so every opening starts from the current values. */}
      <ProjectForm
        project={project}
        onClose={onClose}
        onConflict={onConflict}
        onSaved={onSaved}
      />
    </Dialog>
  );
}

const noFailure: FormFailure = { fields: {}, form: null, conflict: false };

function ProjectForm({
  project,
  onClose,
  onConflict,
  onSaved,
}: Omit<ProjectFormDialogProps, 'open'>) {
  const [name, setName] = useState(project?.name ?? '');
  const [description, setDescription] = useState(project?.description ?? '');
  const [keyPrefix, setKeyPrefix] = useState(project?.keyPrefix ?? '');
  const [targetDate, setTargetDate] = useState(project?.targetDate ?? '');
  const [version, setVersion] = useState(project?.version);
  // A new project's prefix follows its name until the person types one.
  const chosenPrefix = useRef(project !== undefined);
  const prefixField = useRef<HTMLInputElement>(null);
  const targetField = useRef<HTMLInputElement>(null);
  const [failure, setFailure] = useState(noFailure);
  const [pending, setPending] = useState(false);
  const nameField = useRef<HTMLInputElement>(null);
  const descriptionField = useRef<HTMLTextAreaElement>(null);

  function fail(next: FormFailure) {
    setFailure(next);
    // After the messages are rendered, so that they are read with the field.
    queueMicrotask(() => {
      if (next.fields.name) nameField.current?.focus();
      else if (next.fields.description) descriptionField.current?.focus();
      else if (next.fields.keyPrefix) prefixField.current?.focus();
      else if (next.fields.targetDate) targetField.current?.focus();
    });
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;

    const fields: FormFailure['fields'] = {};
    if (name.trim() === '') fields.name = 'Enter a name.';
    else if (name.trim().length > 120) {
      fields.name = 'The name must be at most 120 characters.';
    }
    if (description.trim().length > 2000) {
      fields.description = 'The description must be at most 2000 characters.';
    }
    const prefix = keyPrefix.trim();
    if (prefix !== '' && !/^[a-z][a-z0-9]{1,9}$/i.test(prefix)) {
      fields.keyPrefix =
        'The key prefix must be 2 to 10 letters or digits, starting with a letter.';
    }
    if (targetField.current?.validity.badInput) {
      fields.targetDate = 'Enter a complete date, or clear it.';
    }
    if (Object.keys(fields).length > 0) {
      fail({ fields, form: null, conflict: false });
      return;
    }

    setFailure(noFailure);
    setPending(true);
    try {
      const input = {
        name,
        description: description.trim() || null,
        keyPrefix: prefix || null,
        targetDate: targetDate || null,
      };
      const saved =
        project && version !== undefined
          ? await updateProject(project.id, { ...input, version })
          : await createProject(input);
      onSaved(saved);
    } catch (error) {
      setPending(false);
      const next = toFormFailure(error, [
        'name',
        'description',
        'keyPrefix',
        'targetDate',
      ]);
      if (next.conflict) onConflict?.();
      fail(next);
    }
  }

  async function loadLatest() {
    if (!project) return;
    setPending(true);
    try {
      const latest = await getProject(project.id);
      setName(latest.name);
      setDescription(latest.description ?? '');
      setKeyPrefix(latest.keyPrefix);
      setTargetDate(latest.targetDate ?? '');
      setVersion(latest.version);
      setFailure(noFailure);
      nameField.current?.focus();
    } catch (error) {
      setFailure(toFormFailure(error, []));
    }
    setPending(false);
  }

  return (
    <form noValidate onSubmit={submit} aria-busy={pending}>
      {failure.conflict && (
        <FormAlert>
          <p>
            This project was changed elsewhere. Loading the latest version
            replaces what you have typed.
          </p>
          <Button variant="quiet" disabled={pending} onClick={loadLatest}>
            Load the latest version
          </Button>
        </FormAlert>
      )}
      {failure.form && <FormAlert>{failure.form}</FormAlert>}
      <TextField
        ref={nameField}
        label="Name"
        required
        value={name}
        error={failure.fields.name}
        onChange={(event) => setName(event.target.value)}
        onBlur={() => {
          if (chosenPrefix.current || name.trim() === '') return;
          void suggestKeyPrefix(name).then(
            (suggestion) => {
              if (!chosenPrefix.current) setKeyPrefix(suggestion);
            },
            // Without a suggestion the server chooses one when the project is saved.
            () => {},
          );
        }}
      />
      <TextArea
        ref={descriptionField}
        label="Description"
        value={description}
        error={failure.fields.description}
        onChange={(event) => setDescription(event.target.value)}
      />
      <TextField
        ref={prefixField}
        label="Key prefix"
        hint={
          project?.keyPrefixLocked
            ? 'Tasks already have keys with this prefix, so it cannot change.'
            : `Task keys will look like ${(keyPrefix.trim() || 'WEB').toUpperCase()}-1.`
        }
        disabled={project?.keyPrefixLocked}
        value={keyPrefix}
        error={failure.fields.keyPrefix}
        autoCapitalize="characters"
        spellCheck={false}
        onChange={(event) => {
          chosenPrefix.current = event.target.value !== '';
          setKeyPrefix(event.target.value);
        }}
      />
      <TextField
        ref={targetField}
        type="date"
        label="Target date"
        min="2000-01-01"
        max="2100-12-31"
        value={targetDate}
        error={failure.fields.targetDate}
        onChange={(event) => setTargetDate(event.target.value)}
      />
      <div className="dialog-actions">
        <Button variant="quiet" onClick={onClose}>
          Cancel
        </Button>
        <Button type="submit" disabled={pending}>
          {pending ? 'Saving…' : project ? 'Save changes' : 'Create project'}
        </Button>
      </div>
    </form>
  );
}
