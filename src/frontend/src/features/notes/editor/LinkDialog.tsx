import { useState, type FormEvent } from 'react';
import { Button } from '../../../shared/ui/Button';
import { Dialog } from '../../../shared/ui/Dialog';
import { TextField } from '../../../shared/ui/TextField';
import { isAllowedLink } from './links';

interface LinkDialogProps {
  /** The address of the link at the caret, or empty when there is none. */
  href: string;
  onApply: (href: string) => void;
  onRemove: () => void;
  onClose: () => void;
}

export function LinkDialog({
  href,
  onApply,
  onRemove,
  onClose,
}: LinkDialogProps) {
  const [value, setValue] = useState(href);
  const [error, setError] = useState<string>();

  function submit(event: FormEvent) {
    event.preventDefault();
    const address = value.trim();
    if (!isAllowedLink(address)) {
      setError(
        'Enter an address that starts with https://, http:// or mailto:',
      );
      return;
    }
    onApply(address);
  }

  return (
    <Dialog open onClose={onClose} title={href ? 'Edit link' : 'Add link'}>
      <form noValidate onSubmit={submit}>
        <TextField
          label="Link address"
          value={value}
          error={error}
          hint="For example https://example.com or mailto:name@example.com"
          onChange={(event) => setValue(event.target.value)}
        />
        {href && (
          <p>
            <a href={href} target="_blank" rel="noopener noreferrer">
              Open the current link
            </a>
          </p>
        )}
        <div className="dialog-actions">
          {href && (
            <Button variant="quiet" onClick={onRemove}>
              Remove link
            </Button>
          )}
          <Button variant="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit">Save link</Button>
        </div>
      </form>
    </Dialog>
  );
}
