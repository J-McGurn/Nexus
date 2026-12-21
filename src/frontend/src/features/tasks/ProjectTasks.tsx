import { useCallback, useState } from 'react';
import { useSearchParams } from 'react-router';
import { useApiResource } from '../../shared/api/useApiResource';
import { changeParams, readChoice, readPage } from '../../shared/listParams';
import { Button } from '../../shared/ui/Button';
import { EmptyState } from '../../shared/ui/EmptyState';
import { SelectField } from '../../shared/ui/SelectField';
import type { Project } from '../projects/api';
import { listTasks, type TaskListRequest, type TaskStatusFilter } from './api';
import { TaskFormDialog } from './TaskFormDialog';
import { TaskResults } from './TaskResults';
import './Tasks.css';

const statuses: readonly TaskStatusFilter[] = ['open', 'completed', 'all'];

/** The tasks section of a project's page. */
export function ProjectTasks({
  project,
  onChanged,
}: {
  project: Project;
  /** Told when the project's tasks change, so that its progress can be read again. */
  onChanged: () => void;
}) {
  const [params, setParams] = useSearchParams();
  const [adding, setAdding] = useState(false);
  const [announcement, setAnnouncement] = useState('');
  const status = readChoice(params, 'status', statuses, 'open');
  const page = readPage(params);
  const request: TaskListRequest = {
    status,
    projectId: project.id,
    sort: 'dueDate',
    direction: 'asc',
    page,
  };
  const tasks = useApiResource(
    `project-tasks ${JSON.stringify(request)}`,
    (signal) => listTasks(request, signal),
  );
  const goToPage = useCallback(
    (next: number) =>
      setParams((current) =>
        changeParams(current, { page: next > 1 ? String(next) : null }),
      ),
    [setParams],
  );

  return (
    <section aria-labelledby="project-tasks-title">
      <div className="section-header">
        <h2 id="project-tasks-title">Tasks</h2>
        <Button onClick={() => setAdding(true)}>Add task</Button>
      </div>
      <div className="filters">
        <SelectField
          label="Show"
          value={status}
          onChange={(event) =>
            setParams((current) =>
              changeParams(current, {
                status:
                  event.target.value === 'open' ? null : event.target.value,
              }),
            )
          }
        >
          <option value="open">Open tasks</option>
          <option value="completed">Completed tasks</option>
          <option value="all">All tasks</option>
        </SelectField>
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      <TaskResults
        resource={tasks}
        page={page}
        onPageChange={goToPage}
        showProject={false}
        onChanged={() => {
          setAnnouncement('');
          onChanged();
        }}
        empty={
          project.progress.totalTasks === 0 ? (
            <EmptyState title="This project has no tasks yet" icon="empty" />
          ) : (
            <EmptyState
              title={
                status === 'completed'
                  ? 'This project has no completed tasks'
                  : 'This project has no open tasks'
              }
              icon="empty"
            />
          )
        }
      />
      <TaskFormDialog
        open={adding}
        defaultProject={{ id: project.id, name: project.name }}
        onClose={() => setAdding(false)}
        onSaved={() => {
          setAdding(false);
          setAnnouncement('Task added.');
          tasks.refresh();
          onChanged();
        }}
      />
    </section>
  );
}
