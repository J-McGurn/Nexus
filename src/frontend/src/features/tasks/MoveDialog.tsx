import { useState, type FormEvent } from 'react';
import { toFormFailure } from '../../shared/api/formErrors';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { FormAlert } from '../../shared/ui/FormAlert';
import { TextArea } from '../../shared/ui/TextArea';
import { moveTask, type AllowedMove, type Task } from './api';

interface MoveDialogProps {
  task: Task;
  /** A move that needs a reason, or null when the dialog is closed. */
  move: AllowedMove | null;
  onClose: () => void;
  onMoved: (task: Task) => void;
}

const wording = {
  block: {
    title: (key: string) => `Block ${key}`,
    label: 'What is it waiting for?',
    action: 'Block task',
  },
  cancel: {
    title: (key: string) => `Cancel ${key}`,
    label: 'Why will it not be done?',
    action: 'Cancel task',
  },
} as const;

/** Asks why, which blocking and cancelling require. */
export function MoveDialog({ task, move, onClose, onMoved }: MoveDialogProps) {
  const words = wording[move?.move === 'cancel' ? 'cancel' : 'block'];
  return (
    <Dialog
      open={move !== null}
      onClose={onClose}
      title={words.title(task.key)}
    >
      {move && (
        <ReasonForm
          task={task}
          move={move}
          onClose={onClose}
          onMoved={onMoved}
        />
      )}
    </Dialog>
  );
}

function ReasonForm({
  task,
  move,
  onClose,
  onMoved,
}: MoveDialogProps & { move: AllowedMove }) {
  const words = wording[move.move === 'cancel' ? 'cancel' : 'block'];
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string>();
  const [problem, setProblem] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    const text = reason.trim();
    if (text === '' || text.length > 500) {
      setError(
        text === '' ? 'Say why.' : 'The reason must be at most 500 characters.',
      );
      event.currentTarget.querySelector('textarea')?.focus();
      return;
    }
    setError(undefined);
    setProblem(null);
    setPending(true);
    try {
      onMoved(await moveTask(task.id, move.move, text));
    } catch (failure) {
      setPending(false);
      const described = toFormFailure(failure, ['reason']);
      setError(described.fields.reason);
      setProblem(
        described.conflict
          ? 'The task was changed elsewhere. Close this and try again.'
          : described.form,
      );
    }
  }

  return (
    <form noValidate onSubmit={submit} aria-busy={pending}>
      {problem && <FormAlert>{problem}</FormAlert>}
      <TextArea
        label={words.label}
        required
        value={reason}
        error={error}
        onChange={(event) => setReason(event.target.value)}
      />
      <div className="dialog-actions">
        <Button variant="quiet" onClick={onClose}>
          Go back
        </Button>
        <Button type="submit" disabled={pending}>
          {words.action}
        </Button>
      </div>
    </form>
  );
}
