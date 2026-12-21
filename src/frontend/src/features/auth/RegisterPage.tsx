import { Link, useSearchParams } from 'react-router';
import { AuthForm } from './AuthForm';
import { useAuth } from './authContext';
import {
  passwordLengthProblem,
  passwordMaxLength,
  passwordMinLength,
} from './passwordPolicy';
import { returnToParameter } from './returnTo';

export function RegisterPage() {
  const { register } = useAuth();
  const [params] = useSearchParams();
  const returnTo = params.get(returnToParameter);
  const signInLink = returnTo
    ? `/sign-in?${returnToParameter}=${encodeURIComponent(returnTo)}`
    : '/sign-in';

  return (
    <>
      <title>Create an account · NEXUS</title>
      <AuthForm
        title="Create an account"
        submitLabel="Create account"
        pendingLabel="Creating account…"
        newPassword
        passwordHint={`${passwordMinLength} to ${passwordMaxLength} characters. A phrase of several words works well.`}
        validate={({ email, password }) => ({
          email: email.trim() ? undefined : 'Enter your email address.',
          password: password
            ? (passwordLengthProblem(password) ?? undefined)
            : 'Enter a password.',
        })}
        submit={({ email, password }) => register(email, password)}
        footer={
          <>
            Already have an account? <Link to={signInLink}>Sign in</Link>
          </>
        }
      />
    </>
  );
}
