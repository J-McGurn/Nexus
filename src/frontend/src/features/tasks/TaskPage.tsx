import { useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDate, formatDateTime } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { Icon } from '../../shared/ui/Icon';
import { LoadingState } from '../../shared/ui/LoadingState';
import { useAnnouncement } from '../../shared/useAnnouncement';
import { deleteTask, getTask, type Task } from './api';
import { MoveControls } from './MoveControls';
import { TaskActivity } from './TaskActivity';
import { DueDate, TaskStatusBadge } from './TaskBadges';
import { TaskFormDialog } from './TaskFormDialog';
import { priorityName } from './taskText';
import { WorkflowDialog } from './WorkflowDialog';
import './Tasks.css';

/** A task on the whole screen, with its own bar and no app navigation. */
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

  return (
    <>
      <a className="skip-link" href="#main">
        Skip to main content
      </a>
      <header className="task-bar">
        <nav aria-label="Breadcrumb">
          <ol className="breadcrumbs">
            {task?.projectId && (
              <li>
                <Link to={`/projects/${task.projectId}`}>
                  {task.projectName}
                </Link>
              </li>
            )}
            <li>
              <Link
                to={
                  task?.projectId
                    ? `/projects/${task.projectId}?tab=tasks`
                    : '/tasks'
                }
              >
                Tasks
              </Link>
            </li>
            {task && <li aria-current="page">{task.key}</li>}
          </ol>
        </nav>
        <Link
          className="task-close"
          to={back}
          aria-label="Close and return to the task list"
        >
          <Icon name="close" />
        </Link>
      </header>
      <main id="main" tabIndex={-1}>
        {task ? (
          <TaskView task={task} back={back} onChanged={resource.refresh} />
        ) : (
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
        )}
      </main>
    </>
  );
}

function TaskView({
  task,
  back,
  onChanged,
}: {
  task: Task;
  back: string;
  onChanged: () => void;
}) {
  const navigate = useNavigate();
  const [announcement, announce] = useAnnouncement();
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
      announce('Link copied.');
    } catch {
      announce(`Copy this link: ${link}`);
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
        <p className="task-key">{task.key} · Task</p>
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
        <p role="status" className="announcement muted">
          {announcement}
        </p>
        {problem && <FormAlert>{problem}</FormAlert>}
        <section className="task-section" aria-labelledby="description-title">
          <h2 id="description-title">Description</h2>
          <p className={task.description ? 'description' : 'muted'}>
            {task.description ?? 'No description'}
          </p>
        </section>
        <TaskActivity taskId={task.id} changed={task.updatedUtc} />
      </div>

      <section className="task-aside" aria-label="Details">
        <h2>Status</h2>
        <p>
          <TaskStatusBadge status={task.status} />
        </p>
        {task.statusReason && (
          <p className="feed-text">Reason: {task.statusReason}</p>
        )}
        <MoveControls
          task={task}
          onMoved={(_, message) => {
            setProblem(null);
            announce(message);
            onChanged();
          }}
          onProblem={(message) => {
            announce('');
            setProblem(message);
            onChanged();
          }}
        />
        <p>
          <Button
            variant="quiet"
            aria-haspopup="dialog"
            onClick={() => setShowWorkflow(true)}
          >
            View workflow
          </Button>
        </p>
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
