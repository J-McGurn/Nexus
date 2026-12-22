import { useAnnouncement } from '../../shared/useAnnouncement';
import { TaskBrowser } from './TaskBrowser';

export function TasksPage() {
  const [announcement, announce] = useAnnouncement();

  return (
    <>
      <title>Tasks · NEXUS</title>
      <div className="page-header">
        <h1>Tasks</h1>
      </div>
      <p role="status" className="announcement muted">
        {announcement}
      </p>
      <TaskBrowser announce={announce} />
    </>
  );
}
