import {
  useRef,
  useState,
  type ComponentProps,
  type FormEvent,
  type ReactNode,
} from 'react';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';
import { TextField } from '../../shared/ui/TextField';
import { toFormErrors, type FormErrors } from './authErrors';

interface AuthFormProps {
  title: string;
  /** The label of the button, which is replaced by `pendingLabel` while the request runs. */
  submitLabel: string;
  pendingLabel: string;
  /** Whether the password is a new one, which decides what a password manager offers. */
  newPassword: boolean;
  /** Extra text above the form, such as a notice that the session ended. */
  notice?: ReactNode;
  /** Checks the values before anything is sent. Returns messages, or none when they are acceptable. */
  validate: (values: { email: string; password: string }) => FormErrors;
  /** Sends the request. A rejection is turned into messages. */
  submit: (values: { email: string; password: string }) => Promise<void>;
  /** The links under the form. */
  footer: ReactNode;
  /** The hint for the password field. */
  passwordHint?: string;
}

/**
 * The form that the sign-in and registration pages share. It is a native form, so Enter submits it. The messages
 * are linked to their fields, a problem that belongs to the whole form is announced, focus moves to the first
 * field with a problem, and the button is disabled while the request runs. It has no `maxlength` on the password:
 * an over-long password gets an error and is never cut short.
 */
export function AuthForm({
  title,
  submitLabel,
  pendingLabel,
  newPassword,
  notice,
  validate,
  submit,
  footer,
  passwordHint,
}: AuthFormProps) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [errors, setErrors] = useState<FormErrors>({});
  const [pending, setPending] = useState(false);
  const emailField = useRef<HTMLInputElement>(null);
  const passwordField = useRef<HTMLInputElement>(null);
  const formError = useRef<HTMLParagraphElement>(null);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;

    const problems = validate({ email, password });
    if (problems.email || problems.password || problems.form) {
      setErrors(problems);
      (problems.email ? emailField : passwordField).current?.focus();
      return;
    }

    setErrors({});
    setPending(true);
    try {
      await submit({ email, password });
    } catch (error) {
      const failure = toFormErrors(error);
      setErrors(failure);
      setPending(false);
      // Wait for the message to be rendered before moving focus to the field it belongs to.
      queueMicrotask(() => {
        if (failure.email) emailField.current?.focus();
        else if (failure.password) passwordField.current?.focus();
        else formError.current?.focus();
      });
    }
    // On success the page is replaced by the one the user is going to, so there is nothing more to update.
  }

  const emailProps: ComponentProps<typeof TextField> = {
    label: 'Email address',
    type: 'email',
    name: 'email',
    autoComplete: 'username',
    required: true,
    value: email,
    error: errors.email,
    onChange: (event) => setEmail(event.target.value),
    ref: emailField,
    spellCheck: false,
    autoCapitalize: 'none',
  };

  return (
    <section className="auth-card" aria-labelledby="auth-title">
      <h1 id="auth-title">{title}</h1>
      {notice}
      <form noValidate onSubmit={onSubmit} aria-busy={pending}>
        {errors.form && (
          <p ref={formError} role="alert" tabIndex={-1} className="form-error">
            <Icon name="warning" />
            <span>{errors.form}</span>
          </p>
        )}
        <TextField {...emailProps} />
        <TextField
          label="Password"
          type="password"
          name="password"
          autoComplete={newPassword ? 'new-password' : 'current-password'}
          required
          hint={passwordHint}
          value={password}
          error={errors.password}
          onChange={(event) => setPassword(event.target.value)}
          ref={passwordField}
        />
        <Button type="submit" disabled={pending} className="auth-submit">
          {pending ? pendingLabel : submitLabel}
        </Button>
      </form>
      <p className="auth-footer">{footer}</p>
    </section>
  );
}
