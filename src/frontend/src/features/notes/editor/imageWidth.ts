/** The width of an image is a whole share, in percent, of the width of the text. */
export const widthStep = 10;

export const clampWidth = (value: number): number =>
  Math.min(100, Math.max(10, Math.round(value)));
