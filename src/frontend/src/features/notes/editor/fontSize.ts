/** The sizes that text can be given, in pixels at the browser's default text size. The server accepts only these. */
export const fontSizes: readonly number[] = [
  12, 14, 16, 18, 20, 24, 28, 32, 40, 48,
];

/** The size that a block's text has when none is chosen, as the stylesheet sets it. */
export function blockFontSize(headingLevel: number | null): number {
  return headingLevel === null ? 16 : ([28, 21, 18][headingLevel - 1] ?? 16);
}

/** The next size up or down from `current`, or null at the end of the range. */
export function stepFontSize(current: number, by: 1 | -1): number | null {
  const next =
    by > 0
      ? fontSizes.find((size) => size > current)
      : [...fontSizes].reverse().find((size) => size < current);
  return next ?? null;
}
