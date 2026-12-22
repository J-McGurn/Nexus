import { useCallback, useEffect, useState } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router';
import { totalPages } from '../../shared/api/paging';
import { useApiResource } from '../../shared/api/useApiResource';
import { changeParams, readChoice, readPage } from '../../shared/listParams';
import { Button } from '../../shared/ui/Button';
import { DataTable, type Column } from '../../shared/ui/DataTable';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { Pagination } from '../../shared/ui/Pagination';
import { SearchForm, searchMaxLength } from '../../shared/ui/SearchForm';
import { SelectField } from '../../shared/ui/SelectField';
import { StaleNotice } from '../../shared/ui/StaleNotice';
import {
  getProject,
  listProjectOptions,
  projectOptionLimit,
  type SortDirection,
} from '../projects/api';
import {
  listTasks,
  taskStatuses,
  type Task,
  type TaskListRequest,
  type TaskSort,
  type TaskStatusFilter,
} from './api';
import { DueDate, Priority, TaskStatusBadge } from './TaskBadges';
import { TaskFormDialog } from './TaskFormDialog';
import { statusLabels } from './taskText';
import './Tasks.css';

const statusFilters: readonly TaskStatusFilter[] = [
  'open',
  ...taskStatuses,
  'all',
];
const sorts: readonly (TaskSort | 'default')[] = [
  'default',
  'key',
  'title',
  'project',
  'status',
  'priority',
  'dueDate',
];
const directions: readonly SortDirection[] = ['asc', 'desc'];
const projectIdPattern =
  /^(none|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/i;

function columns(showProject: boolean, from: string): Column<Task>[] {
  const to = (task: Task) => ({ to: `/tasks/${task.id}`, state: { from } });
  return [
    {
      key: 'key',
      header: 'Key',
      sort: 'key',
      cell: (task) => (
        <Link className="task-key" {...to(task)}>
          {task.key}
        </Link>
      ),
    },
    {
      key: 'title',
      header: 'Summary',
      sort: 'title',
      className: 'column-wide',
      cell: (task) => <Link {...to(task)}>{task.title}</Link>,
    },
    ...(showProject
      ? [
          {
            key: 'project',
            header: 'Project',
            sort: 'project',
            cell: (task: Task) =>
              task.projectId ? (
                <Link to={`/projects/${task.projectId}`}>
                  {task.projectName}
                </Link>
              ) : (
                <span className="muted">None</span>
              ),
          },
        ]
      : []),
    {
      key: 'status',
      header: 'Status',
      sort: 'status',
      cell: (task) => <TaskStatusBadge status={task.status} />,
    },
    {
      key: 'priority',
      header: 'Priority',
      sort: 'priority',
      cell: (task) => <Priority value={task.priority} />,
    },
    {
      key: 'dueDate',
      header: 'Due',
      sort: 'dueDate',
      cell: (task) => <DueDate task={task} />,
    },
  ];
}

interface TaskBrowserProps {
  /** Set on a project's page: its tasks only, with no project column or filter. */
  project?: { id: string; name: string; taskCount: number };
  /** A task that was just added from outside the table, so that it can say when the list leaves it out. */
  addedTask?: Task;
  /** Told when a task has been added, so that figures can be read again. */
  onChanged?: () => void;
  /** Told of something worth announcing. */
  announce: (message: string) => void;
}

/**
 * The table of tasks with its search, filters, sorting and paging, all kept in the address. It is the app's task
 * list and the Tasks tab of each project.
 */
export function TaskBrowser({
  project,
  addedTask,
  onChanged,
  announce,
}: TaskBrowserProps) {
  const [params, setParams] = useSearchParams();
  const location = useLocation();
  const [creating, setCreating] = useState(false);

  const status = readChoice(params, 'status', statusFilters, 'open');
  const projectParam = params.get('projectId') ?? '';
  const chosenProject =
    !project && projectIdPattern.test(projectParam) ? projectParam : '';
  const search = (params.get('q') ?? '').trim().slice(0, searchMaxLength);
  const sort = readChoice(params, 'sort', sorts, 'default');
  const direction = readChoice(params, 'direction', directions, 'asc');
  const page = readPage(params);
  const filtered = status !== 'open' || search !== '' || chosenProject !== '';

  const request: TaskListRequest = {
    status,
    projectId: project?.id ?? (chosenProject || undefined),
    search: search || undefined,
    sort: sort === 'default' ? undefined : sort,
    direction,
    page,
  };
  const requestKey = `tasks ${JSON.stringify(request)}`;
  const tasks = useApiResource(requestKey, async (signal) => {
    const result = await listTasks(request, signal);
    // Tell "no tasks at all" apart from "no open tasks".
    let hasAny = result.totalCount > 0 || filtered;
    if (!hasAny) {
      hasAny = project
        ? project.taskCount > 0
        : (await listTasks({ status: 'all', pageSize: 1 }, signal)).totalCount >
          0;
    }
    return { ...result, hasAny };
  });

  // The last task created here, the list it was created into, and what that list showed at the time.
  const [created, setCreated] = useState<{
    task: Task;
    request: string;
    before: unknown;
  } | null>(() =>
    addedTask ? { task: addedTask, request: requestKey, before: null } : null,
  );

  // Forgotten once the list asks for something else, so that going back does not bring the note with it.
  if (created !== null && created.request !== requestKey) setCreated(null);

  const change = useCallback(
    (changes: Record<string, string | null>) =>
      setParams((current) => changeParams(current, changes)),
    [setParams],
  );
  const goToPage = useCallback(
    (next: number) => change({ page: next > 1 ? String(next) : null }),
    [change],
  );
  // Keeps the tab of a project's page.
  const reset = () =>
    change({
      status: null,
      projectId: null,
      q: null,
      sort: null,
      direction: null,
    });

  const loaded = tasks.state.kind === 'success' ? tasks.state.value : null;
  const shown = loaded ?? tasks.lastValue;
  const total =
    tasks.state.kind === 'error' || !shown ? null : shown.totalCount;

  // A page that no longer exists gives way to the last one.
  const pastTheEnd =
    loaded !== null &&
    loaded.items.length === 0 &&
    loaded.totalCount > 0 &&
    page > 1;
  const lastPage = shown ? totalPages(shown) : 1;
  useEffect(() => {
    if (pastTheEnd) goToPage(lastPage);
  }, [pastTheEnd, lastPage, goToPage]);

  // Only once the list has been read again since the task was added.
  const leftOut =
    created !== null &&
    loaded !== null &&
    loaded !== created.before &&
    !loaded.items.some((task) => task.id === created.task.id)
      ? created.task
      : null;

  const create = <Button onClick={() => setCreating(true)}>Create task</Button>;

  return (
    <>
      <SearchForm
        label="Search summary or key"
        value={search}
        onSearch={(value) => change({ q: value })}
      />
      <div className="filters">
        {!project && (
          <ProjectFilter
            value={chosenProject}
            onChange={(value) => change({ projectId: value })}
          />
        )}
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
          {taskStatuses.map((value) => (
            <option key={value} value={value}>
              {statusLabels[value]}
            </option>
          ))}
          <option value="all">All</option>
        </SelectField>
      </div>
      <div className="section-header results-summary">
        <p role="status" className="muted">
          {total === null ? '' : `${total} ${total === 1 ? 'task' : 'tasks'}`}
        </p>
        <div className="actions">
          {(filtered || sort !== 'default') && (
            <Button variant="quiet" onClick={reset}>
              Reset filters
            </Button>
          )}
          {create}
        </div>
      </div>

      <p role="status" className="announcement muted">
        {leftOut && (
          <>
            <Link
              to={`/tasks/${leftOut.id}`}
              state={{ from: location.pathname + location.search }}
            >
              {leftOut.key}
            </Link>{' '}
            created. The filters or the page leave it out of this list.
          </>
        )}
      </p>
      <StaleNotice message={tasks.refreshError} onRetry={tasks.refresh} />

      {tasks.state.kind === 'loading' && (
        <LoadingState label="Loading tasks…" />
      )}
      {tasks.state.kind === 'error' && (
        <FormAlert>
          <p>{tasks.state.message}</p>
          <Button variant="quiet" onClick={tasks.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {loaded && loaded.items.length === 0 && !pastTheEnd && (
        <NoTasks
          filtered={filtered}
          hasAny={loaded.hasAny}
          onProject={project !== undefined}
        />
      )}
      {loaded && loaded.items.length > 0 && (
        <DataTable
          label="Tasks"
          columns={columns(!project, location.pathname + location.search)}
          rows={loaded.items}
          rowKey={(task) => task.id}
          // The default order is by priority first, and the heading says so.
          sort={sort === 'default' ? 'priority' : sort}
          direction={sort === 'default' ? 'asc' : direction}
          onSort={(next, way) => change({ sort: next, direction: way })}
        />
      )}
      {shown && tasks.state.kind !== 'error' && (
        <Pagination
          page={page}
          pageSize={shown.pageSize}
          totalCount={shown.totalCount}
          onChange={goToPage}
        />
      )}

      <TaskFormDialog
        open={creating}
        defaultProject={project}
        onClose={() => setCreating(false)}
        onSaved={(task) => {
          setCreating(false);
          announce(`${task.key} created.`);
          setCreated({ task, request: requestKey, before: loaded });
          tasks.refresh();
          onChanged?.();
        }}
      />
    </>
  );
}

function NoTasks({
  filtered,
  hasAny,
  onProject,
}: {
  filtered: boolean;
  hasAny: boolean;
  onProject: boolean;
}) {
  if (filtered) {
    return <EmptyState title="No tasks match these filters" icon="empty" />;
  }
  if (hasAny) {
    return (
      <EmptyState
        title={
          onProject
            ? 'This project has no open tasks'
            : 'You have no open tasks'
        }
        icon="empty"
      >
        Choose Done, Cancelled or All under Status to see the others.
      </EmptyState>
    );
  }
  return (
    <EmptyState
      title={
        onProject ? 'This project has no tasks yet' : 'You have no tasks yet'
      }
      icon="empty"
    />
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
