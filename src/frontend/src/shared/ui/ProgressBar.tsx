import './ProgressBar.css';

interface ProgressBarProps {
  /** The accessible name, which says whose progress it is. */
  label: string;
  percent: number;
  /** The progress in words, shown under the bar. */
  text: string;
}

export function ProgressBar({ label, percent, text }: ProgressBarProps) {
  return (
    <div className="progress">
      <div
        className="progress-track"
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={percent}
        aria-valuetext={text}
      >
        <div className="progress-fill" style={{ width: `${percent}%` }} />
      </div>
      <p className="progress-text">{text}</p>
    </div>
  );
}
