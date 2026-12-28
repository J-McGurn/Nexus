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
  folder:
    'M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z',
  chevronRight: 'M9 6l6 6-6 6',
  chevronLeft: 'M15 6l-6 6 6 6',
  flag: 'M6 21V4M6 4h11l-2.5 4L17 12H6',
  repeat:
    'M4 12V9a3 3 0 0 1 3-3h12M16 3l3 3-3 3M20 12v3a3 3 0 0 1-3 3H5M8 21l-3-3 3-3',
  more: 'M5.5 12h.01M12 12h.01M18.5 12h.01',
  plus: 'M12 5v14M5 12h14',
  textSmaller: 'M3 18 8.5 6 14 18M5 14h7M16 9h6',
  textLarger: 'M3 18 8.5 6 14 18M5 14h7M16 9h6M19 6v6',
  image:
    'M3 5h18v14H3zM8.5 9a1.5 1.5 0 1 0 0 3 1.5 1.5 0 0 0 0-3zM21 16l-5-5-8 8',
  attachment:
    'M20 11.5 12 19.5a5 5 0 0 1-7-7l8.5-8.5a3.5 3.5 0 0 1 5 5L10 17.5a2 2 0 0 1-3-3l7.5-7.5',
  table: 'M4 5h16v14H4zM4 10h16M4 14.5h16M10 5v14',
  checklist: 'M3.5 6.5 5 8l3-3M3.5 16.5 5 18l3-3M11 6.5h10M11 16.5h10',
  bulletList: 'M9 6h12M9 12h12M9 18h12M4 6h.01M4 12h.01M4 18h.01',
  numberedList: 'M10 6h11M10 12h11M10 18h11M4 4.5h1v4M3.5 15.5h2l-2 3h2',
  link: 'M10 14a4 4 0 0 0 6 .5l3-3a4 4 0 0 0-5.7-5.7l-1.5 1.5M14 10a4 4 0 0 0-6-.5l-3 3a4 4 0 0 0 5.7 5.7l1.5-1.5',
  alignLeft: 'M4 6h16M4 10h10M4 14h16M4 18h10',
  alignCenter: 'M4 6h16M7 10h10M4 14h16M7 18h10',
  alignRight: 'M4 6h16M10 10h10M4 14h16M10 18h10',
  undo: 'M9 14 4 9l5-5M4 9h10.5a5.5 5.5 0 0 1 0 11H11',
  redo: 'm15 14 5-5-5-5M20 9H9.5a5.5 5.5 0 0 0 0 11H13',
  progress: 'M12 4a8 8 0 1 0 8 8M12 4a8 8 0 0 1 8 8M12 8v4l3 2',
  lock: 'M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3',
  // A plain capital G, the mark of an entry from Google. It is not Google's logo.
  google: 'M18 7.5A7.5 7.5 0 1 0 19.5 12H12',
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
