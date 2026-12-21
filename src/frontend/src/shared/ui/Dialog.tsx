import { useEffect, useId, useRef, type ReactNode } from 'react';
import { Button } from './Button';
import { Icon } from './Icon';
import './Dialog.css';

interface DialogProps {
  open: boolean;
  /** Called when the user dismisses the dialog: Escape, the close button or a click outside it. */
  onClose: () => void;
  /** The dialog's heading, which is also its accessible name. */
  title: string;
  children: ReactNode;
}

/**
 * A modal dialog built on the native `dialog` element. The browser makes the rest of the page
 * inert, keeps keyboard focus inside the dialog, closes it on Escape, and returns focus to the
 * control that opened it. The content is only rendered while the dialog is open.
 */
export function Dialog({ open, onClose, title, children }: DialogProps) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    if (open && !element.open) element.showModal();
    if (!open && element.open) element.close();
  }, [open]);

  // A click on the backdrop dismisses the dialog. This is a pointer shortcut only: keyboard users
  // have Escape and the close button, so the listener is not a keyboard-inaccessible control. The
  // panel fills the dialog, so only a click on the backdrop has the dialog itself as its target.
  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    function closeOnBackdropClick(event: MouseEvent) {
      if (event.target === element) onClose();
    }
    element.addEventListener('click', closeOnBackdropClick);
    return () => element.removeEventListener('click', closeOnBackdropClick);
  }, [onClose]);

  return (
    <dialog
      ref={dialog}
      className="dialog"
      aria-labelledby={titleId}
      // Also fires after the code above closes the dialog, when `open` is already false.
      onClose={() => {
        if (open) onClose();
      }}
    >
      {open && (
        <div className="dialog-panel">
          <div className="dialog-header">
            <h2 id={titleId} className="dialog-title">
              {title}
            </h2>
            <Button variant="quiet" aria-label="Close" onClick={onClose}>
              <Icon name="close" />
            </Button>
          </div>
          {children}
        </div>
      )}
    </dialog>
  );
}
