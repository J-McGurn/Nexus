import { useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDate, formatDateTime } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { StaleNotice } from '../../shared/ui/StaleNotice';
import { useAnnouncement } from '../../shared/useAnnouncement';
import { deleteTask, getTask, type Task } from './api';
import { MoveControls } from './MoveControls';
import { TaskActivity } from './TaskActivity';
import { DueDate, TaskStatusBadge } from './TaskBadges';
import { TaskFormDialog } from './TaskFormDialog';
import { priorityName } from './taskText';
import { WorkflowDialog } from './WorkflowDialog';
import './Tasks.css';

/** A task in full view, beside the app navigation. */
export function TaskPage() {
  const { taskId = '' } = useParams();
  // Keyed, so that nothing of one task's page carries over to another's.
  return <TaskScreen key={taskId} taskId={taskId} />;
}

/** The list the person came from, when the page was reached from one. */
function useReturnPath(task: Task | undefined): string {
  const state = useLocation().state as { from?: unknown } | null;
  const from = state?.from;
  if (
    typeof from === 'string' &&
    from.startsWith('/') &&
    !from.startsWith('//')
  ) {
    return from;
  }
  return task?.projectId ? `/projects/${task.projectId}?tab=tasks` : '/tasks';
}

function TaskScreen({ taskId }: { taskId: string }) {
  const resource = useApiResource(`task ${taskId}`, (signal) =>
    getTask(taskId, signal),
  );
  const { state } = resource;
  const task = state.kind === 'success' ? state.value : undefined;
  const back = useReturnPath(task);

  if (task) {
    return (
      <TaskView
        task={task}
        back={back}
        refreshError={resource.refreshError}
        onChanged={resource.refresh}
      />
    );
  }

  return (
    <div className="task-layout">
      <div>
        {state.kind === 'error' && state.status === 404 ? (
          <>
            <title>Task not found · NEXUS</title>
            <h1>Task not found</h1>
            <p>The task does not exist, or it has been deleted.</p>
            <p>
              <Link to="/tasks">Back to tasks</Link>
            </p>
          </>
        ) : (
          <>
            <title>Task · NEXUS</title>
            <h1>Task</h1>
            {state.kind === 'error' ? (
              <FormAlert>
                <p>{state.message}</p>
                <Button variant="quiet" onClick={resource.reload}>
                  Try again
                </Button>
              </FormAlert>
            ) : (
              <LoadingState label="Loading the task…" />
            )}
          </>
        )}
      </div>
    </div>
  );
}

function TaskView({
  task,
  back,
  refreshError,
  onChanged,
}: {
  task: Task;
  back: string;
  refreshError: string | null;
  onChanged: () => void;
}) {
  const navigate = useNavigate();
  const [announcement, announce] = useAnnouncement();
  // Sharing changes nothing on the page, so its result is the one message that is shown.
  const [shared, setShared] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [editing, setEditing] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteProblem, setDeleteProblem] = useState<string | null>(null);
  const [showWorkflow, setShowWorkflow] = useState(false);

  async function share() {
    const link = `${window.location.origin}/tasks/${task.id}`;
    try {
      await navigator.clipboard.writeText(link);
      setShared('Link copied.');
    } catch {
      setShared(`Copy this link: ${link}`);
    }
  }

  async function remove() {
    setDeleting(true);
    setDeleteProblem(null);
    try {
      await deleteTask(task.id);
      void navigate(back, { state: { message: `${task.key} deleted.` } });
    } catch (error) {
      setDeleting(false);
      setDeleteProblem(
        `The task could not be deleted. ${error instanceof Error ? error.message : ''}`,
      );
    }
  }

  return (
    <div className="task-layout">
      <title>{`${task.key} ${task.title} · NEXUS`}</title>
      <div>
        <nav aria-label="Breadcrumb">
          <ol className="breadcrumbs">
            {task.projectId && (
              <li>
                <Link to={`/projects/${task.projectId}`}>
                  {task.projectName}
                </Link>
              </li>
            )}
            <li>
              <Link
                to={
                  task.projectId
                    ? `/projects/${task.projectId}?tab=tasks`
                    : '/tasks'
                }
              >
                Tasks
              </Link>
            </li>
            <li aria-current="page">{task.key}</li>
          </ol>
        </nav>
        <h1>{task.title}</h1>
        <div className="actions" role="group" aria-label="Task actions">
          <Button variant="quiet" onClick={() => setEditing(true)}>
            Edit
          </Button>
          <Button variant="quiet" onClick={() => void share()}>
            Share
          </Button>
          <Button variant="quiet" onClick={() => setConfirming(true)}>
            Delete
          </Button>
        </div>
        {/* What a change did is already on the page, so it is only spoken. */}
        <p role="status" className="visually-hidden">
          {announcement}
        </p>
        <p role="status" className="announcement muted">
          {shared}
        </p>
        {problem && <FormAlert>{problem}</FormAlert>}
        <StaleNotice message={refreshError} onRetry={onChanged} />
        <section className="task-section" aria-labelledby="description-title">
          <h2 id="description-title">Description</h2>
          <p className={task.description ? 'description' : 'muted'}>
            {task.description ?? 'No description'}
          </p>
        </section>
        <TaskActivity taskId={task.id} changed={task.updatedUtc} />
      </div>

      <section className="task-aside" aria-labelledby="details-title">
        <h2 id="details-title">Key details</h2>
        <div className="task-status">
          <div className="task-status-top">
            <p>
              <span className="visually-hidden">Status: </span>
              <TaskStatusBadge status={task.status} />
            </p>
            <button
              type="button"
              className="workflow-link"
              aria-haspopup="dialog"
              onClick={() => setShowWorkflow(true)}
            >
              View workflow
            </button>
          </div>
          {task.statusReason && (
            <p className="feed-text">Reason: {task.statusReason}</p>
          )}
          <MoveControls
            task={task}
            onMoved={(_, message) => {
              setProblem(null);
              setShared('');
              announce(message);
              onChanged();
            }}
            onProblem={(message) => {
              announce('');
              setShared('');
              setProblem(message);
              onChanged();
            }}
          />
        </div>
        <dl className="detail-list">
          <dt>Priority</dt>
          <dd className={`priority priority--${task.priority}`}>
            P{priorityName(task.priority)}
          </dd>
          <dt>Start</dt>
          <dd>{task.startDate ? formatDate(task.startDate) : 'None'}</dd>
          <dt>Due</dt>
          <dd>
            <DueDate task={task} />
          </dd>
          <dt>Project</dt>
          <dd>
            {task.projectId ? (
              <Link to={`/projects/${task.projectId}`}>{task.projectName}</Link>
            ) : (
              'None'
            )}
          </dd>
          <dt>Created</dt>
          <dd>{formatDateTime(task.createdUtc)}</dd>
          <dt>Updated</dt>
          <dd>{formatDateTime(task.updatedUtc)}</dd>
          {task.completedUtc && (
            <>
              <dt>Completed</dt>
              <dd>{formatDateTime(task.completedUtc)}</dd>
            </>
          )}
        </dl>
      </section>

      <TaskFormDialog
        open={editing}
        task={task}
        onClose={() => setEditing(false)}
        onConflict={onChanged}
        onSaved={() => {
          setEditing(false);
          setShared('');
          announce('Task saved.');
          onChanged();
        }}
      />
      <ConfirmDialog
        open={confirming}
        title="Delete this task?"
        confirmLabel="Delete task"
        pendingLabel="Deleting…"
        pending={deleting}
        error={deleteProblem}
        onConfirm={() => void remove()}
        onCancel={() => {
          setConfirming(false);
          setDeleteProblem(null);
        }}
      >
        <p>
          Its comments and history are deleted with it. This cannot be undone.
        </p>
      </ConfirmDialog>
      <WorkflowDialog
        open={showWorkflow}
        onClose={() => setShowWorkflow(false)}
      />
    </div>
  );
}
