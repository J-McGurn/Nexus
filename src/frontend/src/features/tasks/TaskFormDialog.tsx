import { useRef, useState, type FormEvent } from 'react';
import { toFormFailure, type FormFailure } from '../../shared/api/formErrors';
import { useApiResource } from '../../shared/api/useApiResource';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { SelectField } from '../../shared/ui/SelectField';
import { TextArea } from '../../shared/ui/TextArea';
import { TextField } from '../../shared/ui/TextField';
import { listProjectOptions, projectOptionLimit } from '../projects/api';
import {
  createTask,
  getTask,
  priorities,
  priorityLabels,
  updateTask,
  type Task,
  type TaskPriority,
} from './api';

interface TaskFormDialogProps {
  open: boolean;
  /** The task being edited. Without one, the form creates a task. */
  task?: Task;
  /** The project a new task starts in, when it is added from a project's page. */
  defaultProject?: { id: string; name: string };
  onClose: () => void;
  /** Told when the record turns out to have changed, so that the page behind can show it as it is now. */
  onConflict?: () => void;
  onSaved: (task: Task) => void;
}

export function TaskFormDialog({
  open,
  onClose,
  ...form
}: TaskFormDialogProps) {
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title={form.task ? 'Edit task' : 'New task'}
    >
      <TaskForm {...form} onClose={onClose} />
    </Dialog>
  );
}

const noFailure: FormFailure = { fields: {}, form: null, conflict: false };
const fieldOrder = [
  'title',
  'description',
  'projectId',
  'priority',
  'dueDate',
] as const;

function valuesOf(task?: Task, defaultProject?: { id: string }) {
  return {
    title: task?.title ?? '',
    description: task?.description ?? '',
    projectId: task?.projectId ?? defaultProject?.id ?? '',
    priority: task?.priority ?? ('none' as TaskPriority),
    dueDate: task?.dueDate ?? '',
  };
}

function TaskForm({
  task,
  defaultProject,
  onClose,
  onConflict,
  onSaved,
}: Omit<TaskFormDialogProps, 'open'>) {
  const [values, setValues] = useState(() => valuesOf(task, defaultProject));
  const [version, setVersion] = useState(task?.version);
  const [current, setCurrent] = useState(() =>
    task?.projectId
      ? { id: task.projectId, name: task.projectName ?? 'Current project' }
      : defaultProject,
  );
  const [failure, setFailure] = useState(noFailure);
  const [pending, setPending] = useState(false);
  const form = useRef<HTMLFormElement>(null);
  const projects = useApiResource('project-options', listProjectOptions);

  const set = (name: keyof typeof values) => (value: string) =>
    setValues((previous) => ({ ...previous, [name]: value }));

  // Active projects, and the one the task is already in even if it is archived or beyond the limit, so that
  // saving a task never takes it out of its project by accident.
  const loaded =
    projects.state.kind === 'success' ? projects.state.value : null;
  const options = (loaded?.items ?? []).filter(
    (project) => project.status === 'active' || project.id === current?.id,
  );
  const currentListed = options.some((project) => project.id === current?.id);

  function fail(next: FormFailure) {
    setFailure(next);
    const first = fieldOrder.find((field) => next.fields[field]);
    if (!first) return;
    queueMicrotask(() => {
      form.current?.querySelector<HTMLElement>(`[name="${first}"]`)?.focus();
    });
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;

    const fields: FormFailure['fields'] = {};
    const title = values.title.trim();
    if (title === '') fields.title = 'Enter a title.';
    else if (title.length > 200) {
      fields.title = 'The title must be at most 200 characters.';
    }
    if (values.description.trim().length > 4000) {
      fields.description = 'The description must be at most 4000 characters.';
    }
    // A half-typed date has no value, and would otherwise be saved as no date at all.
    const dateInput =
      form.current?.querySelector<HTMLInputElement>('[name="dueDate"]');
    if (dateInput?.validity.badInput) {
      fields.dueDate = 'Enter a complete date, or clear it.';
    } else if (
      values.dueDate !== '' &&
      (values.dueDate < '2000-01-01' || values.dueDate > '2100-12-31')
    ) {
      fields.dueDate =
        'The due date must be between 2000-01-01 and 2100-12-31.';
    }
    if (Object.keys(fields).length > 0) {
      fail({ fields, form: null, conflict: false });
      return;
    }

    setFailure(noFailure);
    setPending(true);
    try {
      const input = {
        title: values.title,
        description: values.description.trim() || null,
        projectId: values.projectId || null,
        priority: values.priority,
        dueDate: values.dueDate || null,
      };
      const saved =
        task && version !== undefined
          ? await updateTask(task.id, { ...input, version })
          : await createTask(input);
      onSaved(saved);
    } catch (error) {
      setPending(false);
      const next = toFormFailure(error, fieldOrder);
      if (next.conflict) onConflict?.();
      fail(next);
    }
  }

  async function loadLatest() {
    if (!task) return;
    setPending(true);
    try {
      const latest = await getTask(task.id);
      setValues(valuesOf(latest));
      setVersion(latest.version);
      setCurrent(
        latest.projectId
          ? {
              id: latest.projectId,
              name: latest.projectName ?? 'Current project',
            }
          : undefined,
      );
      setFailure(noFailure);
    } catch (error) {
      setFailure(toFormFailure(error, []));
    }
    setPending(false);
  }

  return (
    <form ref={form} noValidate onSubmit={submit} aria-busy={pending}>
      {failure.conflict && (
        <FormAlert>
          <p>
            This task was changed elsewhere. Loading the latest version replaces
            what you have typed.
          </p>
          <Button variant="quiet" disabled={pending} onClick={loadLatest}>
            Load the latest version
          </Button>
        </FormAlert>
      )}
      {failure.form && <FormAlert>{failure.form}</FormAlert>}
      <TextField
        name="title"
        label="Title"
        required
        value={values.title}
        error={failure.fields.title}
        onChange={(event) => set('title')(event.target.value)}
      />
      <TextArea
        name="description"
        label="Description"
        value={values.description}
        error={failure.fields.description}
        onChange={(event) => set('description')(event.target.value)}
      />
      <SelectField
        name="projectId"
        label="Project"
        hint={
          loaded && loaded.totalCount > loaded.items.length
            ? `Only the first ${projectOptionLimit} projects, by name, are listed.`
            : undefined
        }
        error={failure.fields.projectId}
        value={values.projectId}
        onChange={(event) => set('projectId')(event.target.value)}
      >
        <option value="">No project</option>
        {current && !currentListed && (
          <option value={current.id}>{current.name}</option>
        )}
        {options.map((project) => (
          <option key={project.id} value={project.id}>
            {project.status === 'archived'
              ? `${project.name} (archived)`
              : project.name}
          </option>
        ))}
      </SelectField>
      {projects.state.kind === 'error' && (
        <FormAlert>
          <p>Your projects could not be loaded.</p>
          <Button variant="quiet" onClick={projects.reload}>
            Try loading projects again
          </Button>
        </FormAlert>
      )}
      <SelectField
        name="priority"
        label="Priority"
        value={values.priority}
        error={failure.fields.priority}
        onChange={(event) => set('priority')(event.target.value)}
      >
        {priorities.map((priority) => (
          <option key={priority} value={priority}>
            {priorityLabels[priority]}
          </option>
        ))}
      </SelectField>
      <TextField
        name="dueDate"
        type="date"
        label="Due date"
        min="2000-01-01"
        max="2100-12-31"
        value={values.dueDate}
        error={failure.fields.dueDate}
        onChange={(event) => set('dueDate')(event.target.value)}
      />
      <div className="dialog-actions">
        {values.dueDate !== '' && (
          <Button
            variant="quiet"
            onClick={() => {
              set('dueDate')('');
              form.current
                ?.querySelector<HTMLElement>('[name="dueDate"]')
                ?.focus();
            }}
          >
            Clear date
          </Button>
        )}
        <Button variant="quiet" onClick={onClose}>
          Cancel
        </Button>
        <Button type="submit" disabled={pending}>
          {pending ? 'Saving…' : task ? 'Save changes' : 'Create task'}
        </Button>
      </div>
    </form>
  );
}
