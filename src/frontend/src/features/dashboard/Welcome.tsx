import { useState } from 'react';
import { formatLongDate, greetingFor, toDateAttribute } from './greeting';
import './Welcome.css';

/** The page heading: a greeting for the time of day, and today's date. */
export function Welcome() {
  // Read once, so the greeting does not change while the page is open.
  const [now] = useState(() => new Date());

  return (
    <div className="welcome">
      <h1>{greetingFor(now)}</h1>
      <p className="welcome-date">
        <time dateTime={toDateAttribute(now)}>{formatLongDate(now)}</time>
      </p>
      <p className="muted">Your personal command centre.</p>
    </div>
  );
}
