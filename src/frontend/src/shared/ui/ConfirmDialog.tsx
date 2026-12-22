import { useEffect, useRef, type ReactNode } from 'react';
import { Button } from './Button';
import { Dialog } from './Dialog';
import { FormAlert } from './FormAlert';

interface ConfirmDialogProps {
  open: boolean;
  title: string;
  /** What will happen, in full sentences. */
  children: ReactNode;
  /** The destructive action, named: "Delete project", not "OK". */
  confirmLabel: string;
  pendingLabel: string;
  pending: boolean;
  /** Set while the action cannot be taken yet. */
  disabled?: boolean;
  /** Why the action failed. The dialog stays open so that it can be tried again. */
  error?: string | null;
  onConfirm: () => void;
  onCancel: () => void;
}

/** Asks before a destructive action. Focus starts on Cancel, so that Enter alone destroys nothing. */
export function ConfirmDialog({
  open,
  title,
  children,
  confirmLabel,
  pendingLabel,
  pending,
  disabled = false,
  error,
  onConfirm,
  onCancel,
}: ConfirmDialogProps) {
  const cancel = useRef<HTMLButtonElement>(null);

  // A parent's effects run after its children's, so the dialog is already open when this moves the focus. It
  // also brings focus back after a failure, when the confirm button that had it was disabled.
  useEffect(() => {
    if (open && !pending) cancel.current?.focus();
  }, [open, pending]);

  return (
    <Dialog open={open} onClose={onCancel} title={title}>
      <div>{children}</div>
      {error && <FormAlert>{error}</FormAlert>}
      <div className="dialog-actions">
        <Button ref={cancel} variant="quiet" onClick={onCancel}>
          Cancel
        </Button>
        <Button
          className="button--danger"
          disabled={pending || disabled}
          onClick={onConfirm}
        >
          {pending ? pendingLabel : confirmLabel}
        </Button>
      </div>
    </Dialog>
  );
}
