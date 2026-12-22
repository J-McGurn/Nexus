import { Button } from './Button';
import { FormAlert } from './FormAlert';

/**
 * Says that what is on screen may be out of date, because reading it again after a change failed. Nothing is shown
 * without a message.
 */
export function StaleNotice({
  message,
  onRetry,
}: {
  message: string | null;
  onRetry: () => void;
}) {
  if (message === null) return null;
  return (
    <FormAlert>
      <p>The latest changes could not be loaded. {message}</p>
      <Button variant="quiet" onClick={onRetry}>
        Try again
      </Button>
    </FormAlert>
  );
}
