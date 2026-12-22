import './Icon.css';

/** Stroke paths on a 24 × 24 grid. */
const paths = {
  home: 'M3 11.5 12 4l9 7.5M5.5 10v9.5h13V10M10 19.5v-5h4v5',
  tasks: 'M4 5h16v14H4zM8.5 12l2.5 2.5 4.5-5',
  notes: 'M6 3h9l4 4v14H6zM14.5 3v4.5H19M9 12h7M9 16h7',
  projects: 'M3 6.5h6l2 2.5h10v9.5H3z',
  calendar: 'M4 6h16v14H4zM4 10h16M8 3v4M16 3v4',
  status: 'M3 12h4l3-7 4 14 3-7h4',
  menu: 'M4 6h16M4 12h16M4 18h16',
  chevronDown: 'M6 9l6 6 6-6',
  close: 'M6 6l12 12M18 6 6 18',
  appearance:
    'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8zM12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4',
  account: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 20c0-3.5 3.6-6 8-6s8 2.5 8 6',
  warning: 'M12 4 3 20h18zM12 10v4.5M12 17.5h.01',
  empty: 'M3 13h5l1.5 3h5L16 13h5M3 13l3-8h12l3 8v6H3z',
  check: 'M5 12.5l4.5 4.5L19 7.5',
  circle: 'M12 4a8 8 0 1 0 0 16 8 8 0 0 0 0-16z',
  archive: 'M3 5h18v4H3zM5 9v10h14V9M10 13h4',
  progress: 'M12 4a8 8 0 1 0 8 8M12 4a8 8 0 0 1 8 8M12 8v4l3 2',
} as const;

export type IconName = keyof typeof paths;

/** A decorative icon. It is hidden from assistive technology, so the label must be in the surrounding text. */
export function Icon({ name }: { name: IconName }) {
  return (
    <svg
      className="icon"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.75"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d={paths[name]} />
    </svg>
  );
}
