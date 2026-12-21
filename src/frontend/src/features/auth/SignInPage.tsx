import { Link, useLocation, useSearchParams } from 'react-router';
import { Icon } from '../../shared/ui/Icon';
import { AuthForm } from './AuthForm';
import { useAuth } from './authContext';
import { passwordMaxLength } from './passwordPolicy';
import { returnToParameter } from './returnTo';

export function SignInPage() {
  const { signIn } = useAuth();
  const [params] = useSearchParams();
  const location = useLocation();
  const expired =
    (location.state as { reason?: string } | null)?.reason === 'expired';
  const returnTo = params.get(returnToParameter);
  const registerLink = returnTo
    ? `/register?${returnToParameter}=${encodeURIComponent(returnTo)}`
    : '/register';

  return (
    <>
      <title>Sign in · NEXUS</title>
      <AuthForm
        title="Sign in"
        submitLabel="Sign in"
        pendingLabel="Signing in…"
        newPassword={false}
        notice={
          expired && (
            <p role="status" className="auth-notice">
              <Icon name="warning" />
              <span>Your session has ended. Sign in again to continue.</span>
            </p>
          )
        }
        validate={({ email, password }) => ({
          email: email.trim() ? undefined : 'Enter your email address.',
          // Only the maximum is checked here. Whether the password is right is the server's answer.
          password: !password
            ? 'Enter your password.'
            : password.length > passwordMaxLength
              ? `The password must be at most ${passwordMaxLength} characters.`
              : undefined,
        })}
        submit={({ email, password }) => signIn(email, password)}
        footer={
          <>
            New to NEXUS? <Link to={registerLink}>Create an account</Link>
          </>
        }
      />
    </>
  );
}
