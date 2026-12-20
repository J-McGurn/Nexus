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
  close: 'M6 6l12 12M18 6 6 18',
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
