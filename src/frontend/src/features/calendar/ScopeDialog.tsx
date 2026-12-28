import { useState } from 'react';
import { Button } from '../../shared/ui/Button';
import { Dialog } from '../../shared/ui/Dialog';
import { RadioGroup } from '../../shared/ui/RadioGroup';
import { scopes, type Scope } from './api';
import { scopeNames } from './scope';

export type ScopeAction = 'change' | 'move' | 'delete';

const titles: Record<ScopeAction, string> = {
  change: 'Save',
  move: 'Move',
  delete: 'Delete',
};

interface ScopeDialogProps {
  /** Stays in the page while closed, so that closing it gives the focus back. */
  open: boolean;
  action: ScopeAction;
  /** The event's title, which the dialog names. */
  title: string;
  /** False when what was changed cannot apply to one occurrence only, such as the rule. */
  allowOccurrence?: boolean;
  onChoose: (scope: Scope) => void;
  onCancel: () => void;
}

/** Which occurrences of a repeating event a change is for. The safest answer is chosen to start with. */
export function ScopeDialog(props: ScopeDialogProps) {
  return (
    <Dialog
      open={props.open}
      onClose={props.onCancel}
      title={`${titles[props.action]} “${props.title}”`}
    >
      <Choice {...props} />
    </Dialog>
  );
}

function Choice({
  action,
  allowOccurrence = true,
  onChoose,
  onCancel,
}: ScopeDialogProps) {
  const [scope, setScope] = useState<Scope>(
    allowOccurrence ? 'occurrence' : 'following',
  );
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        // The form of the editor is not this one.
        event.stopPropagation();
        onChoose(scope);
      }}
    >
      <RadioGroup
        legend="This event repeats. Which occurrences?"
        value={scope}
        options={scopes
          .filter((option) => allowOccurrence || option !== 'occurrence')
          .map((option) => ({ value: option, label: scopeNames[option] }))}
        onChange={setScope}
      />
      <div className="dialog-actions">
        <Button variant="quiet" onClick={onCancel}>
          Cancel
        </Button>
        <Button
          type="submit"
          className={action === 'delete' ? 'button--danger' : undefined}
        >
          {action === 'delete' ? 'Delete' : action === 'move' ? 'Move' : 'Save'}
        </Button>
      </div>
    </form>
  );
}
