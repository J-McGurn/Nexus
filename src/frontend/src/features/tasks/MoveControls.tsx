import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';
import { moveTask, type AllowedMove, type Task } from './api';
import { MoveDialog } from './MoveDialog';
import {
  movedMessage,
  moveLabels,
  moveProblem,
  statusLabels,
} from './taskText';

interface MoveControlsProps {
  task: Task;
  /** Told the task as it is after a move, and a sentence that says what happened. */
  onMoved: (task: Task, message: string) => void;
  /** Told why a move failed. The record should be read again. */
  onProblem: (message: string) => void;
}

/**
 * Next, Previous and More: the only ways a task's status changes. What they offer comes with the task from the
 * server.
 */
export function MoveControls({ task, onMoved, onProblem }: MoveControlsProps) {
  const [pending, setPending] = useState(false);
  const [asking, setAsking] = useState<AllowedMove | null>(null);
  const [open, setOpen] = useState(false);
  const group = useRef<HTMLDivElement>(null);
  const moreButton = useRef<HTMLButtonElement>(null);
  const hadFocus = useRef(false);
  const menuId = useId();

  const next = task.moves.find((move) => move.control === 'next');
  const previous = task.moves.find((move) => move.control === 'previous');
  const more = task.moves.filter((move) => move.control === 'more');

  // A move can take away the very button that was used. Focus then goes to the group of controls.
  useEffect(() => {
    if (!hadFocus.current) return;
    hadFocus.current = false;
    if (!group.current?.contains(document.activeElement)) {
      group.current?.focus();
    }
  }, [task.status]);

  async function run(move: AllowedMove) {
    if (pending) return;
    setOpen(false);
    hadFocus.current = true;
    if (move.needsReason) {
      moreButton.current?.focus();
      setAsking(move);
      return;
    }
    setPending(true);
    try {
      const moved = await moveTask(task.id, move.move);
      onMoved(moved, movedMessage(moved));
    } catch (error) {
      onProblem(moveProblem(error));
    }
    setPending(false);
  }

  function closeOnEscape(event: KeyboardEvent) {
    if (event.key === 'Escape' && open) {
      event.stopPropagation();
      setOpen(false);
      moreButton.current?.focus();
    }
  }

  return (
    <div
      ref={group}
      tabIndex={-1}
      role="group"
      aria-label={`Moves for ${task.key}`}
      className="moves"
    >
      {next && (
        <Button
          variant="quiet"
          aria-disabled={pending}
          title={moveLabels[next.move]}
          onClick={() => void run(next)}
        >
          Next: {statusLabels[next.to]}
        </Button>
      )}
      <Button
        variant="quiet"
        aria-disabled={pending || !previous}
        title={previous ? moveLabels[previous.move] : undefined}
        onClick={() => {
          if (previous) void run(previous);
        }}
      >
        {previous ? `Previous: ${statusLabels[previous.to]}` : 'Previous'}
      </Button>
      {more.length > 0 && (
        // Closes when focus leaves it, so that it never stays open behind what the user moved on to.
        <div
          className="moves-more"
          onBlur={(event) => {
            if (!event.currentTarget.contains(event.relatedTarget)) {
              setOpen(false);
            }
          }}
        >
          <Button
            ref={moreButton}
            variant="quiet"
            aria-expanded={open}
            aria-controls={menuId}
            onClick={() => setOpen(!open)}
            onKeyDown={closeOnEscape}
          >
            More
            <Icon name="chevronDown" />
          </Button>
          <ul id={menuId} className="moves-menu" hidden={!open}>
            {more.map((move) => (
              <li key={move.move}>
                <Button
                  variant="quiet"
                  onClick={() => void run(move)}
                  onKeyDown={closeOnEscape}
                >
                  {moveLabels[move.move]}
                </Button>
              </li>
            ))}
          </ul>
        </div>
      )}
      <MoveDialog
        task={task}
        move={asking}
        onClose={() => setAsking(null)}
        onMoved={(moved) => {
          setAsking(null);
          onMoved(moved, movedMessage(moved));
        }}
      />
    </div>
  );
}
