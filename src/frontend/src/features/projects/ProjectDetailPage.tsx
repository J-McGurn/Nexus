import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { conflictCode } from '../../shared/api/formErrors';
import { ApiError } from '../../shared/api/http';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatInstant } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { ProgressBar } from '../../shared/ui/ProgressBar';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { useAnnouncement } from '../../shared/useAnnouncement';
import { listTasks } from '../tasks/api';
import { ProjectTasks } from '../tasks/ProjectTasks';
import {
  deleteProject,
  getProject,
  progressText,
  setProjectArchived,
  type Project,
} from './api';
import { ProjectFormDialog } from './ProjectFormDialog';
import './Projects.css';

export function ProjectDetailPage() {
  const { projectId = '' } = useParams();
  // Keyed, so that nothing of one project's page carries over to another's.
  return <ProjectDetail key={projectId} projectId={projectId} />;
}

function ProjectDetail({ projectId }: { projectId: string }) {
  const project = useApiResource(`project ${projectId}`, (signal) =>
    getProject(projectId, signal),
  );

  if (project.state.kind === 'success') {
    return (
      <ProjectView project={project.state.value} onChanged={project.refresh} />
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
  onChanged,
}: {
  project: Project;
  onChanged: () => void;
}) {
  const navigate = useNavigate();
  const [announcement, announce] = useAnnouncement();
  const [editing, setEditing] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteProblem, setDeleteProblem] = useState<string | null>(null);
  const [archiving, setArchiving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const archived = project.status === 'archived';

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
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      {problem && <FormAlert>{problem}</FormAlert>}
      <p className={project.description ? 'description' : 'muted'}>
        {project.description ?? 'No description'}
      </p>
      <ProgressBar
        label={`Progress of ${project.name}`}
        percent={project.progress.percent}
        text={progressText(project.progress)}
      />
      <dl className="detail-list">
        <dt>Created</dt>
        <dd>{formatInstant(project.createdUtc)}</dd>
        <dt>Updated</dt>
        <dd>{formatInstant(project.updatedUtc)}</dd>
      </dl>

      <ProjectTasks project={project} onChanged={onChanged} />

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
      </ConfirmDialog>
    </>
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
