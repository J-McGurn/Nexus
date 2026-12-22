import { Link, useLocation } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDate, formatDateTime, formatInstant } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { DataTable } from '../../shared/ui/DataTable';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { getProjectActivity, listTasks, taskStatuses } from '../tasks/api';
import { DueDate, Priority } from '../tasks/TaskBadges';
import { historySummary, statusLabels } from '../tasks/taskText';
import type { Project } from './api';

export function ProjectOverview({ project }: { project: Project }) {
  return (
    <div className="overview">
      <NeedsAttention project={project} />
      <div className="overview-side">
        <section className="panel" aria-labelledby="stage-title">
          <h2 id="stage-title">Status by stage</h2>
          <dl className="stage-list">
            {taskStatuses.map((status) => (
              <div key={status}>
                <dt>{statusLabels[status]}</dt>
                <dd>{project.statusCounts[status]}</dd>
              </div>
            ))}
          </dl>
        </section>
        <RecentActivity project={project} />
        <section className="panel" aria-labelledby="details-title">
          <h2 id="details-title">Details</h2>
          <dl className="detail-list">
            <dt>Created</dt>
            <dd>{formatInstant(project.createdUtc)}</dd>
            <dt>Updated</dt>
            <dd>{formatDateTime(project.updatedUtc)}</dd>
            <dt>Target date</dt>
            <dd>
              {project.targetDate ? formatDate(project.targetDate) : 'None'}
            </dd>
          </dl>
        </section>
      </div>
    </div>
  );
}

/** Open tasks that are overdue or due within a week, in the same order as the Tasks table. */
function NeedsAttention({ project }: { project: Project }) {
  const location = useLocation();
  const tasks = useApiResource(`attention ${project.id}`, (signal) =>
    listTasks(
      { status: 'all', projectId: project.id, due: 'attention' },
      signal,
    ),
  );
  const from = location.pathname + location.search;

  return (
    <section className="panel" aria-labelledby="attention-title">
      <h2 id="attention-title">Needs attention</h2>
      {tasks.state.kind === 'loading' && <LoadingState label="Loading…" />}
      {tasks.state.kind === 'error' && (
        <FormAlert>
          <p>{tasks.state.message}</p>
          <Button variant="quiet" onClick={tasks.reload}>
            Try again
          </Button>
        </FormAlert>
      )}
      {tasks.state.kind === 'success' &&
        tasks.state.value.items.length === 0 && (
          <EmptyState
            title="Nothing is overdue or due this week"
            icon="check"
          />
        )}
      {tasks.state.kind === 'success' && tasks.state.value.items.length > 0 && (
        <DataTable
          label="Needs attention"
          columns={[
            {
              key: 'task',
              header: 'Task',
              className: 'column-wide',
              cell: (task) => (
                <Link to={`/tasks/${task.id}`} state={{ from }}>
                  <span className="task-key">{task.key}</span> {task.title}
                </Link>
              ),
            },
            {
              key: 'due',
              header: 'Due',
              cell: (task) => <DueDate task={task} />,
            },
            {
              key: 'priority',
              header: 'Priority',
              cell: (task) => <Priority value={task.priority} />,
            },
          ]}
          rows={tasks.state.value.items}
          rowKey={(task) => task.id}
        />
      )}
      {tasks.state.kind === 'success' &&
        tasks.state.value.totalCount > tasks.state.value.items.length && (
          <p className="muted">
            Showing {tasks.state.value.items.length} of{' '}
            {tasks.state.value.totalCount}.
          </p>
        )}
    </section>
  );
}

function RecentActivity({ project }: { project: Project }) {
  const activity = useApiResource(
    `activity ${project.id} ${project.updatedUtc} ${JSON.stringify(project.statusCounts)}`,
    (signal) => getProjectActivity(project.id, 5, signal),
  );

  return (
    <section className="panel" aria-labelledby="recent-title">
      <h2 id="recent-title">Recent activity</h2>
      {activity.state.kind === 'loading' && <LoadingState label="Loading…" />}
      {activity.state.kind === 'error' && (
        <p className="muted">The activity could not be loaded.</p>
      )}
      {activity.state.kind === 'success' &&
        (activity.state.value.items.length === 0 ? (
          <p className="muted">No activity yet.</p>
        ) : (
          <ul className="activity-preview">
            {activity.state.value.items.map((entry) => (
              <li key={entry.id}>
                <Link to={`/tasks/${entry.taskId}`}>
                  {historySummary(entry)}
                </Link>
                <span className="muted">
                  {formatInstant(entry.occurredUtc)}
                </span>
              </li>
            ))}
          </ul>
        ))}
    </section>
  );
}
