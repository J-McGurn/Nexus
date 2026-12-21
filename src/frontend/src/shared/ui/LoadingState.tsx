import './LoadingState.css';

interface LoadingStateProps {
  /** What is loading. It is announced by assistive technology, so it must say more than "…". */
  label?: string;
}

/**
 * Shown while content is loading. It is a status message, so assistive technology announces it
 * politely. The spinner is decorative, and stops moving when the user prefers reduced motion.
 */
export function LoadingState({ label = 'Loading…' }: LoadingStateProps) {
  return (
    <p role="status" className="loading-state">
      <span className="spinner" aria-hidden="true" />
      {label}
    </p>
  );
}
