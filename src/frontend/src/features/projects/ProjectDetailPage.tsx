import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { conflictCode } from '../../shared/api/formErrors';
import { ApiError } from '../../shared/api/http';
import { useApiResource } from '../../shared/api/useApiResource';
import { readChoice } from '../../shared/listParams';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { StaleNotice } from '../../shared/ui/StaleNotice';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { Tabs } from '../../shared/ui/Tabs';
import { useAnnouncement } from '../../shared/useAnnouncement';
import { listTasks, type Task } from '../tasks/api';
import { TaskBrowser } from '../tasks/TaskBrowser';
import { TaskFormDialog } from '../tasks/TaskFormDialog';
import {
  deleteProject,
  getProjectWithFigures,
  setProjectArchived,
  type Kpi,
  type Project,
} from './api';
import { ProjectBoard } from './ProjectBoard';
import { ProjectFormDialog } from './ProjectFormDialog';
import { ProjectNotes } from './ProjectNotes';
import { ProjectOverview } from './ProjectOverview';
import { ProjectTimeline } from './ProjectTimeline';
import './Projects.css';

const tabIds = ['overview', 'board', 'tasks', 'notes', 'timeline'] as const;

export function ProjectDetailPage() {
  const { projectId = '' } = useParams();
  // Keyed, so that nothing of one project's page carries over to another's.
  return <ProjectDetail key={projectId} projectId={projectId} />;
}

function ProjectDetail({ projectId }: { projectId: string }) {
  const project = useApiResource(`project ${projectId}`, (signal) =>
    getProjectWithFigures(projectId, signal),
  );

  if (project.state.kind === 'success') {
    return (
      <ProjectView
        project={project.state.value}
        refreshError={project.refreshError}
        onChanged={project.refresh}
      />
    );
  }
  if (project.state.kind === 'error' && project.state.status === 404) {
    return (
      <>
        <title>Project not found · NEXUS</title>
        <h1>Project not found</h1>
        <p>The project does not exist, or it has been deleted.</p>
        <p>
          <Link to="/projects">Back to projects</Link>
        </p>
      </>
    );
  }
  return (
    <>
      <title>Project · NEXUS</title>
      <h1>Project</h1>
      {project.state.kind === 'loading' ? (
        <LoadingState label="Loading the project…" />
      ) : (
        <FormAlert>
          <p>{project.state.message}</p>
          <Button variant="quiet" onClick={project.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
    </>
  );
}

function ProjectView({
  project,
  refreshError,
  onChanged,
}: {
  project: Project;
  refreshError: string | null;
  onChanged: () => void;
}) {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [announcement, announce] = useAnnouncement();
  const [editing, setEditing] = useState(false);
  const [adding, setAdding] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteProblem, setDeleteProblem] = useState<string | null>(null);
  const [archiving, setArchiving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  // Rebuilds the open tab after a task is added from the header.
  const [added, setAdded] = useState(0);
  const [addedTask, setAddedTask] = useState<Task>();
  const archived = project.status === 'archived';
  const tab = readChoice(params, 'tab', tabIds, 'overview');

  const counts = project.statusCounts;
  const taskCount =
    counts.toDo +
    counts.inProgress +
    counts.blocked +
    counts.done +
    counts.cancelled;
  const openCount = counts.toDo + counts.inProgress + counts.blocked;

  async function toggleArchived() {
    if (archiving) return;
    setArchiving(true);
    setProblem(null);
    announce('');
    try {
      await setProjectArchived(project.id, !archived);
      announce(archived ? 'Project unarchived.' : 'Project archived.');
      onChanged();
    } catch (error) {
      setProblem(
        `The project could not be updated. ${error instanceof Error ? error.message : ''}`,
      );
    }
    setArchiving(false);
  }

  async function remove() {
    setDeleting(true);
    setDeleteProblem(null);
    try {
      await deleteProject(project.id);
      void navigate('/projects', { state: { message: 'Project deleted.' } });
    } catch (error) {
      setDeleting(false);
      setDeleteProblem(
        error instanceof ApiError && error.code === conflictCode
          ? 'The project’s tasks changed while it was being deleted. Try again.'
          : `The project could not be deleted. ${error instanceof Error ? error.message : ''}`,
      );
    }
  }

  return (
    <>
      <title>{`${project.name} · NEXUS`}</title>
      <p>
        <Link to="/projects">Back to projects</Link>
      </p>
      <div className="page-header page-header--record">
        <h1>{project.name}</h1>
        <StatusBadge
          label={archived ? 'Archived' : 'Active'}
          icon={archived ? 'archive' : 'circle'}
        />
      </div>
      <div className="actions">
        <Button variant="quiet" onClick={() => setEditing(true)}>
          Edit
        </Button>
        <Button
          variant="quiet"
          aria-disabled={archiving}
          onClick={() => void toggleArchived()}
        >
          {archived ? 'Unarchive' : 'Archive'}
        </Button>
        <Button variant="quiet" onClick={() => setConfirming(true)}>
          Delete
        </Button>
        <Button onClick={() => setAdding(true)}>Add task</Button>
      </div>
      <p role="status" className="visually-hidden">
        {announcement}
      </p>
      {problem && <FormAlert>{problem}</FormAlert>}
      <StaleNotice message={refreshError} onRetry={onChanged} />
      <p className={project.description ? 'description' : 'muted'}>
        {project.description ?? 'No description'}
      </p>

      <Figures figures={project.kpis ?? []} />

      <Tabs
        label="Project views"
        tabs={[
          { id: 'overview', label: 'Overview' },
          { id: 'board', label: 'Board' },
          { id: 'tasks', label: 'Tasks', count: openCount },
          { id: 'notes', label: 'Notes' },
          { id: 'timeline', label: 'Timeline' },
        ]}
        selected={tab}
        // Each tab starts with its own filters, so only the tab stays in the address.
        onSelect={(next) => {
          setAddedTask(undefined);
          setParams(next === 'overview' ? {} : { tab: next }, {
            replace: true,
          });
        }}
      >
        <div key={`${tab} ${added}`}>
          {tab === 'overview' && <ProjectOverview project={project} />}
          {tab === 'board' && (
            <ProjectBoard project={project} onChanged={onChanged} />
          )}
          {tab === 'tasks' && (
            <TaskBrowser
              project={{ id: project.id, name: project.name, taskCount }}
              addedTask={addedTask}
              onChanged={onChanged}
              announce={announce}
            />
          )}
          {tab === 'notes' && <ProjectNotes project={project} />}
          {tab === 'timeline' && <ProjectTimeline project={project} />}
        </div>
      </Tabs>

      <TaskFormDialog
        open={adding}
        defaultProject={{ id: project.id, name: project.name }}
        onClose={() => setAdding(false)}
        onSaved={(task) => {
          setAdding(false);
          announce(`${task.key} added.`);
          setAddedTask(task);
          setAdded((count) => count + 1);
          onChanged();
        }}
      />
      <ProjectFormDialog
        open={editing}
        project={project}
        onClose={() => setEditing(false)}
        onConflict={onChanged}
        onSaved={() => {
          setEditing(false);
          announce('Project saved.');
          onChanged();
        }}
      />
      <ConfirmDialog
        open={confirming}
        title="Delete this project?"
        confirmLabel="Delete project"
        pendingLabel="Deleting…"
        pending={deleting}
        error={deleteProblem}
        onConfirm={() => void remove()}
        onCancel={() => {
          setConfirming(false);
          setDeleteProblem(null);
        }}
      >
        <p>This cannot be undone.</p>
        <KeptTasks projectId={project.id} />
        <p>
          Notes and folders associated with it are kept, and no longer have a
          project.
        </p>
      </ConfirmDialog>
    </>
  );
}

/** The project's key figures, in the order the server gives them. A new figure needs no change here. */
function Figures({ figures }: { figures: Kpi[] }) {
  return (
    <ul className="kpis" aria-label="Key figures">
      {figures.map((figure) => (
        <li
          key={figure.key}
          className={
            figure.key === 'overdue' && figure.value > 0
              ? 'panel kpi kpi--alert'
              : 'panel kpi'
          }
        >
          <span className="kpi-title">{figure.title}</span>
          <span className="kpi-value">
            {figure.value}
            {figure.format === 'percent' && '%'}
          </span>
          {figure.format === 'percent' && (
            <span className="progress-track" aria-hidden="true">
              <span
                className="progress-fill"
                style={{ width: `${figure.value}%` }}
              />
            </span>
          )}
          {figure.detail && <span className="kpi-detail">{figure.detail}</span>}
        </li>
      ))}
    </ul>
  );
}

/** Says what happens to the tasks. It is read when the dialog opens. */
function KeptTasks({ projectId }: { projectId: string }) {
  const tasks = useApiResource(`task-count ${projectId}`, (signal) =>
    listTasks({ status: 'all', projectId, pageSize: 1 }, signal),
  );
  let text = 'Checking this project’s tasks…';
  if (tasks.state.kind === 'error') {
    text = 'Its tasks will be kept and will no longer belong to a project.';
  } else if (tasks.state.kind === 'success') {
    const count = tasks.state.value.totalCount;
    text =
      count === 0
        ? 'It has no tasks.'
        : count === 1
          ? 'Its 1 task will be kept and will no longer belong to a project.'
          : `Its ${count} tasks will be kept and will no longer belong to a project.`;
  }
  return <p>{text}</p>;
}
