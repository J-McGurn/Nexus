import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import {
  dueState,
  formatDate,
  formatInstant,
  localToday,
} from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { useAnnouncement } from '../../shared/useAnnouncement';
import {
  deleteTask,
  getTask,
  priorityLabels,
  setTaskCompleted,
  type Task,
} from './api';
import { TaskFormDialog } from './TaskFormDialog';
import './Tasks.css';

export function TaskDetailPage() {
  const { taskId = '' } = useParams();
  // Keyed, so that nothing of one task's page carries over to another's.
  return <TaskDetail key={taskId} taskId={taskId} />;
}

function TaskDetail({ taskId }: { taskId: string }) {
  const task = useApiResource(`task ${taskId}`, (signal) =>
    getTask(taskId, signal),
  );

  if (task.state.kind === 'success') {
    return <TaskView task={task.state.value} onChanged={task.refresh} />;
  }
  if (task.state.kind === 'error' && task.state.status === 404) {
    return (
      <>
        <title>Task not found · NEXUS</title>
        <h1>Task not found</h1>
        <p>The task does not exist, or it has been deleted.</p>
        <p>
          <Link to="/tasks">Back to tasks</Link>
        </p>
      </>
    );
  }
  return (
    <>
      <title>Task · NEXUS</title>
      <h1>Task</h1>
      {task.state.kind === 'loading' ? (
        <LoadingState label="Loading the task…" />
      ) : (
        <FormAlert>
          <p>{task.state.message}</p>
          <Button variant="quiet" onClick={task.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
    </>
  );
}

function TaskView({ task, onChanged }: { task: Task; onChanged: () => void }) {
  const navigate = useNavigate();
  const [announcement, announce] = useAnnouncement();
  const [editing, setEditing] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteProblem, setDeleteProblem] = useState<string | null>(null);
  const [toggling, setToggling] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const completed = task.status === 'completed';
  const due = dueState(task.dueDate, localToday(), completed);

  async function toggle() {
    if (toggling) return;
    setToggling(true);
    setProblem(null);
    announce('');
    try {
      await setTaskCompleted(task.id, !completed);
      announce(completed ? 'Task reopened.' : 'Task completed.');
      onChanged();
    } catch (error) {
      setProblem(
        `The task could not be updated. ${error instanceof Error ? error.message : ''}`,
      );
    }
    setToggling(false);
  }

  async function remove() {
    setDeleting(true);
    setDeleteProblem(null);
    try {
      await deleteTask(task.id);
      void navigate('/tasks', { state: { message: 'Task deleted.' } });
    } catch (error) {
      setDeleting(false);
      setDeleteProblem(
        `The task could not be deleted. ${error instanceof Error ? error.message : ''}`,
      );
    }
  }

  return (
    <>
      <title>{`${task.title} · NEXUS`}</title>
      <p>
        <Link to="/tasks">Back to tasks</Link>
      </p>
      <div className="page-header page-header--record">
        <h1>{task.title}</h1>
        <StatusBadge
          label={completed ? 'Completed' : 'Open'}
          icon={completed ? 'check' : 'circle'}
          tone={completed ? 'success' : 'neutral'}
        />
      </div>
      <div className="actions">
        <Button aria-disabled={toggling} onClick={() => void toggle()}>
          {completed ? 'Reopen' : 'Complete'}
        </Button>
        <Button variant="quiet" onClick={() => setEditing(true)}>
          Edit
        </Button>
        <Button variant="quiet" onClick={() => setConfirming(true)}>
          Delete
        </Button>
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      {problem && <FormAlert>{problem}</FormAlert>}
      <dl className="detail-list">
        <dt>Project</dt>
        <dd>
          {task.projectId ? (
            <Link to={`/projects/${task.projectId}`}>{task.projectName}</Link>
          ) : (
            'No project'
          )}
        </dd>
        <dt>Priority</dt>
        <dd>{priorityLabels[task.priority]}</dd>
        <dt>Due date</dt>
        <dd>
          {task.dueDate ? (
            <time dateTime={task.dueDate}>{formatDate(task.dueDate)}</time>
          ) : (
            'No due date'
          )}{' '}
          {due === 'overdue' && (
            <StatusBadge label="Overdue" icon="warning" tone="danger" />
          )}
          {due === 'today' && <StatusBadge label="Due today" icon="calendar" />}
        </dd>
        <dt>Created</dt>
        <dd>{formatInstant(task.createdUtc)}</dd>
        <dt>Updated</dt>
        <dd>{formatInstant(task.updatedUtc)}</dd>
        {task.completedUtc && (
          <>
            <dt>Completed</dt>
            <dd>{formatInstant(task.completedUtc)}</dd>
          </>
        )}
      </dl>
      <h2>Description</h2>
      <p className={task.description ? 'description' : 'muted'}>
        {task.description ?? 'No description'}
      </p>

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
        <p>This cannot be undone.</p>
      </ConfirmDialog>
    </>
  );
}
