import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import type { Paged } from '../../shared/api/paging';
import type { ApiResource } from '../../shared/api/useApiResource';
import { formatInstant } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { Pagination } from '../../shared/ui/Pagination';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { setTaskCompleted, type Task } from './api';
import { TaskPriorityAndDue } from './TaskMeta';
import './Tasks.css';

interface TaskResultsProps {
  resource: ApiResource<Paged<Task>>;
  page: number;
  onPageChange: (page: number) => void;
  /** Whether each row names its project. A project's own page does not need to. */
  showProject: boolean;
  /** Shown when a successful load has nothing to list. */
  empty: ReactNode;
  /** Told after a task was completed or reopened. */
  onChanged?: () => void;
}

/**
 * The tasks of one page, with their completion checkboxes, and the loading, empty, error and paging that go with
 * them. It is used by the task list and by each project's page.
 */
export function TaskResults({
  resource,
  page,
  onPageChange,
  showProject,
  empty,
  onChanged,
}: TaskResultsProps) {
  const { state, lastValue, reload, refresh } = resource;
  const [announcement, setAnnouncement] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());
  // What a checkbox shows while the answer is on its way, and until the reloaded list arrives. It is tied to the
  // version that was on screen, so it is ignored as soon as newer data is shown.
  const [chosen, setChosen] = useState<ReadonlyMap<string, boolean>>(new Map());
  const container = useRef<HTMLDivElement>(null);
  const toggled = useRef<{
    id: string;
    index: number;
    version: string;
  } | null>(null);

  const tasks = state.kind === 'success' ? state.value.items : null;
  const paged = state.kind === 'success' ? state.value : lastValue;

  // A page that no longer exists, for example after the last task on it was deleted, gives way to the last one.
  const pastTheEnd =
    state.kind === 'success' &&
    state.value.items.length === 0 &&
    state.value.totalCount > 0 &&
    page > 1;
  const lastPage = paged
    ? Math.max(1, Math.ceil(paged.totalCount / paged.pageSize))
    : 1;
  useEffect(() => {
    if (pastTheEnd) onPageChange(lastPage);
  }, [pastTheEnd, lastPage, onPageChange]);

  // A completed task leaves a list of open ones, and takes the focus with it. Put the focus on the row that
  // took its place, or on the list when there is none.
  useEffect(() => {
    const last = toggled.current;
    if (!last || !tasks) return;
    const still = tasks.find((task) => task.id === last.id);
    if (still) {
      // Forget it once the list shows the change and the task is still there.
      if (still.version !== last.version) toggled.current = null;
      return;
    }
    toggled.current = null;
    if (document.activeElement && document.activeElement !== document.body) {
      return;
    }
    const boxes =
      container.current?.querySelectorAll<HTMLInputElement>(
        'input[type="checkbox"]',
      ) ?? [];
    const next = boxes[Math.min(last.index, boxes.length - 1)];
    (next ?? container.current)?.focus();
  }, [tasks]);

  async function toggle(task: Task, index: number, completed: boolean) {
    if (pending.has(task.id)) return;
    const key = `${task.id}:${task.version}`;
    toggled.current = { id: task.id, index, version: task.version };
    setProblem(null);
    setAnnouncement('');
    setPending((current) => new Set(current).add(task.id));
    setChosen((current) => new Map(current).set(key, completed));
    try {
      await setTaskCompleted(task.id, completed);
      setAnnouncement(completed ? 'Task completed.' : 'Task reopened.');
      refresh();
      onChanged?.();
    } catch (error) {
      toggled.current = null;
      setChosen((current) => {
        const next = new Map(current);
        next.delete(key);
        return next;
      });
      setProblem(
        `The task could not be updated. ${error instanceof Error ? error.message : ''}`,
      );
    }
    setPending((current) => {
      const next = new Set(current);
      next.delete(task.id);
      return next;
    });
  }

  return (
    <div ref={container} tabIndex={-1} className="results">
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      {problem && <FormAlert>{problem}</FormAlert>}
      {state.kind === 'loading' && <LoadingState label="Loading tasks…" />}
      {state.kind === 'error' && (
        <FormAlert>
          <p>{state.message}</p>
          <Button variant="quiet" onClick={reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {tasks && tasks.length === 0 && !pastTheEnd && empty}
      {tasks && tasks.length > 0 && (
        <ul className="record-list" aria-label="Tasks">
          {tasks.map((task, index) => {
            const completed =
              chosen.get(`${task.id}:${task.version}`) ??
              task.status === 'completed';
            return (
              <li key={task.id} className="record">
                <label className="record-check">
                  <input
                    type="checkbox"
                    className="choice-input"
                    aria-label={`Mark ${task.title} as completed`}
                    aria-disabled={pending.has(task.id)}
                    checked={completed}
                    onChange={(event) =>
                      void toggle(task, index, event.target.checked)
                    }
                  />
                </label>
                <div className="record-body">
                  <Link className="record-title" to={`/tasks/${task.id}`}>
                    {task.title}
                  </Link>
                  <p className="record-meta">
                    {task.status === 'completed' && (
                      <StatusBadge
                        label="Completed"
                        icon="check"
                        tone="success"
                      />
                    )}
                    <TaskPriorityAndDue task={task} />
                    {showProject && task.projectId && (
                      <Link to={`/projects/${task.projectId}`}>
                        {task.projectName}
                      </Link>
                    )}
                    <span>Updated {formatInstant(task.updatedUtc)}</span>
                  </p>
                </div>
              </li>
            );
          })}
        </ul>
      )}
      {paged && state.kind !== 'error' && (
        <Pagination
          page={page}
          pageSize={paged.pageSize}
          totalCount={paged.totalCount}
          onChange={onPageChange}
        />
      )}
    </div>
  );
}
