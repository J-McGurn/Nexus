import { useState } from 'react';
import {
  accents,
  type Accent,
  type Theme,
} from '../shared/appearance/appearance';
import { useAppearance } from '../shared/appearance/appearanceContext';
import { Button } from '../shared/ui/Button';
import { Dialog } from '../shared/ui/Dialog';
import { Icon } from '../shared/ui/Icon';
import { RadioGroup } from '../shared/ui/RadioGroup';

const themeOptions: readonly { value: Theme; label: string; hint?: string }[] =
  [
    {
      value: 'system',
      label: 'Match my device',
      hint: 'Follows the light or dark setting of your operating system.',
    },
    { value: 'light', label: 'Light' },
    { value: 'dark', label: 'Dark' },
  ];

const accentLabels: Record<Accent, string> = {
  blue: 'Blue',
  teal: 'Teal',
  violet: 'Violet',
  rose: 'Rose',
};

const accentOptions = accents.map((accent) => ({
  value: accent,
  label: accentLabels[accent],
}));

/** A header button that opens the dialog for choosing the theme and accent colour. */
export function AppearanceDialog() {
  const [open, setOpen] = useState(false);
  const { appearance, setAppearance, storage, saveFailed } = useAppearance();

  return (
    <>
      <Button
        variant="quiet"
        className="appearance-button"
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        <Icon name="appearance" />
        <span className="header-action-label">Appearance</span>
      </Button>
      <Dialog open={open} onClose={() => setOpen(false)} title="Appearance">
        <p className="muted">
          {storage === 'account'
            ? 'Changes apply straight away. They are saved to your account, so they follow you to every device you sign in on.'
            : 'Changes apply straight away. They are saved in this browser, on this device.'}
        </p>
        {saveFailed && (
          <p role="alert" className="form-error">
            <Icon name="warning" />
            <span>
              Your account could not be updated, so this change applies on this
              device only for now. Try changing it again later.
            </span>
          </p>
        )}
        <RadioGroup
          legend="Theme"
          options={themeOptions}
          value={appearance.theme}
          onChange={(theme) => setAppearance({ ...appearance, theme })}
        />
        <RadioGroup
          legend="Accent colour"
          options={accentOptions}
          value={appearance.accent}
          onChange={(accent) => setAppearance({ ...appearance, accent })}
        />
        <div className="dialog-actions">
          <Button onClick={() => setOpen(false)}>Done</Button>
        </div>
      </Dialog>
    </>
  );
}
