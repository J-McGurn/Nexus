import { ConfirmDialog } from '../../shared/ui/ConfirmDialog';
import type { ResetOccurrence } from './api';
import { resetLine } from './scope';

interface ResetDialogProps {
  /** The occurrences the change would reset. Null keeps the dialog closed. */
  occurrences: ResetOccurrence[] | null;
  confirmLabel: string;
  onConfirm: () => void;
  onCancel: () => void;
}

/**
 * Says, before a change to a series is saved, which of the occurrences that were changed or deleted on their own it
 * would reset. Cancelling saves nothing.
 */
export function ResetDialog({
  occurrences,
  confirmLabel,
  onConfirm,
  onCancel,
}: ResetDialogProps) {
  const count = occurrences?.length ?? 0;
  return (
    <ConfirmDialog
      open={occurrences !== null}
      title="Reset changed occurrences?"
      confirmLabel={confirmLabel}
      pendingLabel="Saving…"
      pending={false}
      onConfirm={onConfirm}
      onCancel={onCancel}
    >
      <p>
        This change does not fit{' '}
        {count === 1
          ? '1 occurrence that you changed or deleted on its own:'
          : `${count} occurrences that you changed or deleted on their own:`}
      </p>
      <ul className="cal-reset">
        {occurrences?.map((occurrence) => (
          <li key={occurrence.occurrenceStart}>{resetLine(occurrence)}</li>
        ))}
      </ul>
      <p>Cancel to leave the event as it is.</p>
    </ConfirmDialog>
  );
}
