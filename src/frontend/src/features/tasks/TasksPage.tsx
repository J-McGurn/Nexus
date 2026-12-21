import { useCallback, useState } from 'react';
import { useSearchParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { changeParams, readChoice, readPage } from '../../shared/listParams';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { SearchForm, searchMaxLength } from '../../shared/ui/SearchForm';
import { SelectField } from '../../shared/ui/SelectField';
import { useAnnouncement } from '../../shared/useAnnouncement';
import {
  getProject,
  listProjectOptions,
  projectOptionLimit,
  type SortDirection,
} from '../projects/api';
import {
  listTasks,
  priorities,
  priorityLabels,
  type DueWindow,
  type TaskListRequest,
  type TaskPriority,
  type TaskSort,
  type TaskStatusFilter,
} from './api';
import { TaskFormDialog } from './TaskFormDialog';
import { TaskResults } from './TaskResults';
import './Tasks.css';

const statuses: readonly TaskStatusFilter[] = ['open', 'completed', 'all'];
const dueWindows: readonly (DueWindow | 'any')[] = [
  'any',
  'overdue',
  'today',
  'upcoming',
  'none',
];
const sorts: readonly TaskSort[] = ['dueDate', 'created', 'title', 'priority'];
const directions: readonly SortDirection[] = ['asc', 'desc'];
// The useful rows first: soonest due, newest, alphabetical and most important.
const defaultDirections: Record<TaskSort, SortDirection> = {
  dueDate: 'asc',
  created: 'desc',
  title: 'asc',
  priority: 'desc',
};
const projectIdPattern =
  /^(none|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/i;

export function TasksPage() {
  const [params, setParams] = useSearchParams();
  const [announcement, announce] = useAnnouncement();
  const [creating, setCreating] = useState(false);

  const status = readChoice(params, 'status', statuses, 'open');
  const priority = readChoice<TaskPriority | 'any'>(
    params,
    'priority',
    ['any', ...priorities],
    'any',
  );
  const due = readChoice(params, 'due', dueWindows, 'any');
  const projectParam = params.get('projectId') ?? '';
  const projectId = projectIdPattern.test(projectParam) ? projectParam : '';
  const search = (params.get('q') ?? '').trim().slice(0, searchMaxLength);
  const sort = readChoice(params, 'sort', sorts, 'dueDate');
  const direction = readChoice(
    params,
    'direction',
    directions,
    defaultDirections[sort],
  );
  const page = readPage(params);
  const filtered =
    status !== 'open' ||
    priority !== 'any' ||
    due !== 'any' ||
    projectId !== '' ||
    search !== '';

  const request: TaskListRequest = {
    status,
    projectId: projectId || undefined,
    priority: priority === 'any' ? undefined : priority,
    due: due === 'any' ? undefined : due,
    search: search || undefined,
    sort,
    direction,
    page,
  };
  const tasks = useApiResource(
    `tasks ${JSON.stringify(request)}`,
    async (signal) => {
      const result = await listTasks(request, signal);
      // Tell "no tasks at all" apart from "no open tasks".
      let hasAny = result.totalCount > 0 || filtered;
      if (!hasAny) {
        const all = await listTasks({ status: 'all', pageSize: 1 }, signal);
        hasAny = all.totalCount > 0;
      }
      return { ...result, hasAny };
    },
  );

  const change = useCallback(
    (changes: Record<string, string | null>) =>
      setParams((current) => changeParams(current, changes)),
    [setParams],
  );
  const goToPage = useCallback(
    (next: number) => change({ page: next > 1 ? String(next) : null }),
    [change],
  );
  const reset = () => setParams(new URLSearchParams());

  const shown =
    tasks.state.kind === 'success' ? tasks.state.value : tasks.lastValue;
  const total =
    tasks.state.kind === 'error' || !shown ? null : shown.totalCount;

  return (
    <>
      <title>Tasks · NEXUS</title>
      <div className="page-header">
        <h1>Tasks</h1>
        <Button onClick={() => setCreating(true)}>New task</Button>
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>

      <SearchForm
        label="Search task titles"
        value={search}
        onSearch={(value) => change({ q: value })}
      />
      <div className="filters">
        <SelectField
          label="Status"
          value={status}
          onChange={(event) =>
            change({
              status: event.target.value === 'open' ? null : event.target.value,
            })
          }
        >
          <option value="open">Open</option>
          <option value="completed">Completed</option>
          <option value="all">All</option>
        </SelectField>
        <ProjectFilter
          value={projectId}
          onChange={(value) => change({ projectId: value })}
        />
        <SelectField
          label="Priority"
          value={priority}
          onChange={(event) =>
            change({
              priority:
                event.target.value === 'any' ? null : event.target.value,
            })
          }
        >
          <option value="any">Any priority</option>
          {priorities.map((value) => (
            <option key={value} value={value}>
              {priorityLabels[value]}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Due"
          value={due}
          onChange={(event) =>
            change({
              due: event.target.value === 'any' ? null : event.target.value,
            })
          }
        >
          <option value="any">Any time</option>
          <option value="overdue">Overdue</option>
          <option value="today">Due today</option>
          <option value="upcoming">Upcoming</option>
          <option value="none">No due date</option>
        </SelectField>
        <SelectField
          label="Sort by"
          value={sort}
          onChange={(event) =>
            // Each sort has its own useful direction, so choosing one forgets the previous direction.
            change({
              sort:
                event.target.value === 'dueDate' ? null : event.target.value,
              direction: null,
            })
          }
        >
          <option value="dueDate">Due date</option>
          <option value="created">Date created</option>
          <option value="title">Title</option>
          <option value="priority">Priority</option>
        </SelectField>
        <SelectField
          label="Direction"
          value={direction}
          onChange={(event) =>
            change({
              direction:
                event.target.value === defaultDirections[sort]
                  ? null
                  : event.target.value,
            })
          }
        >
          <option value="asc">Ascending</option>
          <option value="desc">Descending</option>
        </SelectField>
      </div>
      <div className="section-header results-summary">
        <p role="status" className="muted">
          {total === null ? '' : `${total} ${total === 1 ? 'task' : 'tasks'}`}
        </p>
        {filtered && (
          <Button variant="quiet" onClick={reset}>
            Reset filters
          </Button>
        )}
      </div>

      <TaskResults
        resource={tasks}
        page={page}
        onPageChange={goToPage}
        showProject
        empty={
          filtered ? (
            <EmptyState title="No tasks match these filters" icon="empty" />
          ) : shown?.hasAny ? (
            <EmptyState title="You have no open tasks" icon="empty">
              Choose Completed or All under Status to see finished tasks.
            </EmptyState>
          ) : (
            <EmptyState
              title="You have no tasks yet"
              icon="empty"
              action={
                <Button onClick={() => setCreating(true)}>New task</Button>
              }
            />
          )
        }
      />

      <TaskFormDialog
        open={creating}
        onClose={() => setCreating(false)}
        onSaved={() => {
          setCreating(false);
          announce('Task created.');
          tasks.refresh();
        }}
      />
    </>
  );
}

/** All projects, tasks without one, or one project. */
function ProjectFilter({
  value,
  onChange,
}: {
  value: string;
  onChange: (value: string) => void;
}) {
  const options = useApiResource('project-options', listProjectOptions);
  const items =
    options.state.kind === 'success' ? options.state.value.items : [];
  const beyondList =
    value !== '' &&
    value !== 'none' &&
    !items.some((project) => project.id === value);
  // A chosen project that is not among those listed still has to be shown by name.
  const missing = options.state.kind === 'success' && beyondList ? value : '';
  const chosen = useApiResource(`project-name ${missing}`, async (signal) =>
    missing ? await getProject(missing, signal) : null,
  );
  const chosenName =
    chosen.state.kind === 'success' ? chosen.state.value?.name : undefined;
  const truncated =
    options.state.kind === 'success' &&
    options.state.value.totalCount > items.length;

  return (
    <SelectField
      label="Project"
      hint={
        options.state.kind === 'error'
          ? 'Your projects could not be loaded.'
          : truncated
            ? `Only the first ${projectOptionLimit} projects, by name, are listed.`
            : undefined
      }
      value={value}
      onChange={(event) => onChange(event.target.value)}
    >
      <option value="">All projects</option>
      <option value="none">No project</option>
      {beyondList && (
        <option value={value}>{chosenName ?? 'Selected project'}</option>
      )}
      {items.map((project) => (
        <option key={project.id} value={project.id}>
          {project.status === 'archived'
            ? `${project.name} (archived)`
            : project.name}
        </option>
      ))}
    </SelectField>
  );
}
