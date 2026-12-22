import { useId } from 'react';
import { Dialog } from '../../shared/ui/Dialog';

const description =
  'Tasks move down from To do, to In progress, to Done, by Start and Complete. ' +
  'The reverse moves are Return to To do, and Reopen from Done to In progress. ' +
  'Block and Cancel are possible from To do and In progress, and a blocked task can also be cancelled. ' +
  'Unblock returns a task to the status it had, and Reopen returns a cancelled task to To do.';

function Box({
  x,
  y,
  width,
  name,
  meaning,
  side,
}: {
  x: number;
  y: number;
  width: number;
  name: string;
  meaning: string;
  side?: boolean;
}) {
  const middle = x + width / 2;
  return (
    <>
      <rect
        className={side ? 'side' : undefined}
        x={x}
        y={y}
        width={width}
        height={56}
        rx={12}
      />
      <text className="name" x={middle} y={y + 24} textAnchor="middle">
        {name}
      </text>
      <text x={middle} y={y + 44} textAnchor="middle">
        {meaning}
      </text>
    </>
  );
}

/** The one workflow of every task, as a short diagram with the same information in words. */
export function WorkflowDialog({
  open,
  onClose,
}: {
  open: boolean;
  onClose: () => void;
}) {
  // Only letters, digits and underscores, so that it can be named in a url() reference.
  const id = `arrow${useId().replace(/[^a-zA-Z0-9_]/g, '')}`;
  const arrow = `url(#${id})`;
  return (
    <Dialog open={open} onClose={onClose} title="Task workflow">
      <svg
        className="workflow-diagram"
        viewBox="0 0 490 300"
        role="img"
        aria-label={description}
      >
        <defs>
          <marker
            id={id}
            viewBox="0 0 10 10"
            refX="9"
            refY="5"
            markerWidth="7"
            markerHeight="7"
            orient="auto"
          >
            <path d="M0 0 L10 5 L0 10 z" />
          </marker>
        </defs>
        {/* Forward on the main path. */}
        <path className="forward" d="M200 72 V114" markerEnd={arrow} />
        <path className="forward" d="M200 178 V220" markerEnd={arrow} />
        {/* A bracket gathers the open statuses, from which a task can be blocked or cancelled. */}
        <path className="forward" d="M294 42 H310 V146 H294" />
        <path className="forward" d="M310 108 L332 114" markerEnd={arrow} />
        <path className="forward" d="M310 140 L346 210" markerEnd={arrow} />
        <path className="forward" d="M410 158 V210" markerEnd={arrow} />
        {/* The reverse moves: Return to To do, Reopen, Unblock, and Reopen from Cancelled. */}
        <path
          className="back"
          d="M108 140 C60 140, 60 52, 108 52"
          markerEnd={arrow}
        />
        <path
          className="back"
          d="M108 246 C60 246, 60 160, 108 160"
          markerEnd={arrow}
        />
        <path className="back" d="M334 136 H314" markerEnd={arrow} />
        <path className="back" d="M456 242 H480 V24 H294" markerEnd={arrow} />
        <Box x={110} y={14} width={180} name="To do" meaning="Not started" />
        <Box
          x={110}
          y={118}
          width={180}
          name="In progress"
          meaning="Being worked on"
        />
        <Box x={110} y={224} width={180} name="Done" meaning="Finished" />
        <Box
          x={336}
          y={98}
          width={118}
          name="Blocked"
          meaning="Can’t progress"
          side
        />
        <Box
          x={336}
          y={214}
          width={118}
          name="Cancelled"
          meaning="Won’t be done"
          side
        />
      </svg>
      <p className="muted">
        Solid arrows move forward and dashed arrows are the reverse moves. The
        bracket marks the statuses a task can be blocked or cancelled from, and
        Unblock returns it to the one it had.
      </p>
    </Dialog>
  );
}
