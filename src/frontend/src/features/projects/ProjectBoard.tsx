import { useEffect, useRef, useState, type DragEvent } from 'react';
import { Link, useLocation } from 'react-router';
import {
  useApiResource,
  type ApiResource,
} from '../../shared/api/useApiResource';
import type { Paged } from '../../shared/api/paging';
import { Button } from '../../shared/ui/Button';
import { FormAlert } from '../../shared/ui/FormAlert';
import { LoadingState } from '../../shared/ui/LoadingState';
import { StaleNotice } from '../../shared/ui/StaleNotice';
import {
  listTasks,
  moveTask,
  type AllowedMove,
  type Task,
  type TaskStatus,
} from '../tasks/api';
import { MoveControls } from '../tasks/MoveControls';
import { MoveDialog } from '../tasks/MoveDialog';
import { DueDate, Priority } from '../tasks/TaskBadges';
import { movedMessage, moveProblem, statusLabels } from '../tasks/taskText';
import type { Project } from './api';

// Cancelled tasks are never on the board.
type Column = Exclude<TaskStatus, 'cancelled'>;
const columns: readonly Column[] = ['toDo', 'inProgress', 'blocked', 'done'];
const columnSize = 50;

function useColumn(projectId: string, status: Column) {
  return useApiResource(`board ${projectId} ${status}`, (signal) =>
    listTasks({ status, projectId, pageSize: columnSize }, signal),
  );
}

/** The project's live work in four columns. Moving a card is a move of the workflow, by button or by dragging. */
export function ProjectBoard({
  project,
  onChanged,
}: {
  project: Project;
  onChanged: () => void;
}) {
  const toDo = useColumn(project.id, 'toDo');
  const inProgress = useColumn(project.id, 'inProgress');
  const blocked = useColumn(project.id, 'blocked');
  const done = useColumn(project.id, 'done');
  const resources: Record<Column, ApiResource<Paged<Task>>> = {
    toDo,
    inProgress,
    blocked,
    done,
  };

  const [announcement, setAnnouncement] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [dragged, setDragged] = useState<Task | null>(null);
  const [over, setOver] = useState<Column | null>(null);
  const [asking, setAsking] = useState<{
    task: Task;
    move: AllowedMove;
  } | null>(null);
  const board = useRef<HTMLDivElement>(null);
  // A moved card is rebuilt in another column. This names the card, with its new status, that gets the focus back.
  const follow = useRef<string | null>(null);

  const failed = columns.find((c) => resources[c].state.kind === 'error');
  const all = columns.flatMap((c) => resources[c].lastValue?.items ?? []);
  const stale =
    columns.map((c) => resources[c].refreshError).find(Boolean) ?? null;

  useEffect(() => {
    if (!follow.current) return;
    const card = board.current?.querySelector<HTMLElement>(
      `[data-task="${follow.current}"] [role="group"]`,
    );
    // Not there until its new column has been read again.
    if (!card) return;
    if (
      document.activeElement === document.body ||
      board.current?.contains(document.activeElement)
    ) {
      card.focus();
    }
    follow.current = null;
  });

  function refresh() {
    columns.forEach((c) => resources[c].refresh());
    onChanged();
  }

  function moved(task: Task, message: string) {
    follow.current = `${task.id}:${task.status}`;
    setProblem(null);
    setAnnouncement(message);
    refresh();
  }

  function failedMove(message: string) {
    setAnnouncement('');
    setProblem(message);
    refresh();
  }

  async function drop(column: Column) {
    const task = dragged;
    setDragged(null);
    setOver(null);
    if (!task || task.status === column) return;

    // Only a move the server offered. Anything else leaves the card where it was.
    const move = task.moves.find((candidate) => candidate.to === column);
    if (!move) {
      setAnnouncement('');
      setProblem(
        `${task.key} cannot be moved from ${statusLabels[task.status]} to ${statusLabels[column]}.`,
      );
      return;
    }
    if (move.needsReason) {
      setAsking({ task, move });
      return;
    }
    try {
      const after = await moveTask(task.id, move.move);
      moved(after, movedMessage(after));
    } catch (error) {
      failedMove(moveProblem(error));
    }
  }

  if (failed) {
    const state = resources[failed].state;
    return (
      <FormAlert>
        <p>{state.kind === 'error' ? state.message : ''}</p>
        <Button
          variant="quiet"
          onClick={() => columns.forEach((c) => resources[c].reload())}
        >
          Try again
        </Button>
      </FormAlert>
    );
  }

  return (
    <>
      <p role="status" className="visually-hidden">
        {announcement}
      </p>
      {problem && <FormAlert>{problem}</FormAlert>}
      <StaleNotice
        message={stale}
        onRetry={() => columns.forEach((c) => resources[c].refresh())}
      />
      {all.length === 0 && columns.some((c) => !resources[c].lastValue) ? (
        <LoadingState label="Loading the board…" />
      ) : (
        <div ref={board} className="board">
          {columns.map((column) => (
            <BoardColumn
              key={column}
              status={column}
              tasks={resources[column].lastValue}
              highlighted={over === column}
              onDragOver={(event) => {
                if (!dragged) return;
                event.preventDefault();
                setOver(column);
              }}
              onDrop={(event) => {
                event.preventDefault();
                void drop(column);
              }}
              onDragStart={setDragged}
              onDragEnd={() => {
                setDragged(null);
                setOver(null);
              }}
              onMoved={moved}
              onProblem={failedMove}
            />
          ))}
        </div>
      )}
      {asking && (
        <MoveDialog
          task={asking.task}
          move={asking.move}
          onClose={() => setAsking(null)}
          onMoved={(task) => {
            setAsking(null);
            moved(task, movedMessage(task));
          }}
        />
      )}
    </>
  );
}

function BoardColumn({
  status,
  tasks,
  highlighted,
  onDragOver,
  onDrop,
  onDragStart,
  onDragEnd,
  onMoved,
  onProblem,
}: {
  status: Column;
  tasks: Paged<Task> | undefined;
  highlighted: boolean;
  onDragOver: (event: DragEvent) => void;
  onDrop: (event: DragEvent) => void;
  onDragStart: (task: Task) => void;
  onDragEnd: () => void;
  onMoved: (task: Task, message: string) => void;
  onProblem: (message: string) => void;
}) {
  const location = useLocation();
  const from = location.pathname + location.search;
  const items = tasks?.items ?? [];
  const title = statusLabels[status];

  return (
    // Dragging is a shortcut only: every move is also on the card's own buttons.
    <section
      className={highlighted ? 'column column--over' : 'column'}
      aria-label={title}
      onDragOver={onDragOver}
      onDrop={onDrop}
    >
      <div className="column-head">
        <h2>{title}</h2>
        <span className="tab-count">{tasks?.totalCount ?? 0}</span>
      </div>
      {items.length === 0 ? (
        <p className="muted column-empty">No tasks</p>
      ) : (
        <ul className="cards">
          {items.map((task) => (
            <li
              key={task.id}
              className="card-task"
              data-task={`${task.id}:${task.status}`}
              draggable
              onDragStart={(event) => {
                event.dataTransfer?.setData('text/plain', task.key);
                onDragStart(task);
              }}
              onDragEnd={onDragEnd}
            >
              <p className="card-title">
                <Link
                  to={`/tasks/${task.id}`}
                  state={{ from }}
                  draggable={false}
                >
                  <span className="task-key">{task.key}</span> {task.title}
                </Link>
              </p>
              <p className="record-meta">
                <Priority value={task.priority} />
                {task.dueDate && <DueDate task={task} />}
              </p>
              {task.statusReason && (
                <p className="card-reason">{task.statusReason}</p>
              )}
              <MoveControls
                task={task}
                onMoved={onMoved}
                onProblem={onProblem}
              />
            </li>
          ))}
        </ul>
      )}
      {tasks && tasks.totalCount > items.length && (
        <p className="muted column-empty">
          Showing {items.length} of {tasks.totalCount}
        </p>
      )}
    </section>
  );
}
