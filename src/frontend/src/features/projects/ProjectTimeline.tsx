import { Link, useLocation } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { formatDate, localToday } from '../../shared/dates';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { listTasks, type Task } from '../tasks/api';
import { isOverdue, statusLabels } from '../tasks/taskText';
import type { Project } from './api';
import { timelineOf } from './timeline';

const limit = 200;

/** One bar for each dated task, from its start (or creation) to its due date. */
export function ProjectTimeline({ project }: { project: Project }) {
  const tasks = useApiResource(`timeline ${project.id}`, (signal) =>
    listTasks(
      {
        status: 'all',
        projectId: project.id,
        sort: 'dueDate',
        pageSize: limit,
      },
      signal,
    ),
  );

  if (tasks.state.kind === 'loading') {
    return <LoadingState label="Loading the timeline…" />;
  }
  if (tasks.state.kind === 'error') {
    return (
      <FormAlert>
        <p>{tasks.state.message}</p>
        <Button variant="quiet" onClick={tasks.reload}>
          Try again
        </Button>
      </FormAlert>
    );
  }
  return (
    <Chart
      tasks={tasks.state.value.items}
      total={tasks.state.value.totalCount}
    />
  );
}

function Chart({ tasks, total }: { tasks: Task[]; total: number }) {
  const location = useLocation();
  const from = location.pathname + location.search;
  // Cancelled tasks are left out.
  const live = tasks.filter((task) => task.status !== 'cancelled');
  const undated = live.filter((task) => !task.dueDate);
  const chart = timelineOf(
    live.filter((task) => task.dueDate),
    localToday(),
  );
  const link = (task: Task) => (
    <Link to={`/tasks/${task.id}`} state={{ from }}>
      <span className="task-key">{task.key}</span> {task.title}
    </Link>
  );

  if (live.length === 0) {
    return <EmptyState title="There is nothing to show yet" icon="calendar" />;
  }

  return (
    <div className="timeline">
      {chart ? (
        <div className="timeline-scroll">
          <div className="timeline-grid">
            <div className="timeline-row timeline-head" aria-hidden="true">
              <span />
              <span className="timeline-track">
                {chart.ticks.map((tick) => (
                  <span
                    key={tick.date}
                    className="timeline-tick"
                    style={{ left: `${tick.left}%` }}
                  >
                    {formatDate(tick.date).replace(/,? \d{4}$/, '')}
                  </span>
                ))}
              </span>
            </div>
            <ul className="timeline-rows" aria-label="Timeline">
              {chart.bars.map(({ task, start, left, width }) => {
                const late = isOverdue(task);
                const look =
                  task.status === 'done' ? 'done' : late ? 'late' : 'open';
                return (
                  <li key={task.id} className="timeline-row">
                    <span className="timeline-label">{link(task)}</span>
                    <span className="timeline-track">
                      <span
                        className={`timeline-bar timeline-bar--${look}`}
                        style={{ left: `${left}%`, width: `${width}%` }}
                        aria-hidden="true"
                      />
                      <span
                        className="timeline-today"
                        style={{ left: `${chart.todayLeft}%` }}
                        aria-hidden="true"
                      />
                      <span className="visually-hidden">
                        {statusLabels[task.status]}, from {formatDate(start)} to{' '}
                        {formatDate(task.dueDate!)}
                        {late && ', overdue'}
                      </span>
                    </span>
                  </li>
                );
              })}
            </ul>
          </div>
        </div>
      ) : (
        <EmptyState title="No task has a due date yet" icon="calendar" />
      )}
      <p className="muted">
        Today is {formatDate(localToday())}, shown by the line. Red bars are
        overdue and green bars are done. A bar starts at the task’s start date,
        or at the day it was created when it has none. Cancelled tasks are left
        out.
      </p>
      {total > tasks.length && (
        <p className="muted">
          Only the first {tasks.length} of {total} tasks, by due date, are
          shown.
        </p>
      )}
      {undated.length > 0 && (
        <>
          <h2 className="undated-title">No due date</h2>
          <ul className="undated">
            {undated.map((task) => (
              <li key={task.id}>{link(task)}</li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}
