import { describe, expect, it } from 'vitest';
import { blockFontSize, stepFontSize } from './fontSize';

describe('text sizes', () => {
  it('steps up and down the list from the size of the block', () => {
    expect(stepFontSize(blockFontSize(null), 1)).toBe(18);
    expect(stepFontSize(blockFontSize(null), -1)).toBe(14);
    // A heading that is not on the list goes to the nearest size on either side.
    expect(stepFontSize(blockFontSize(2), 1)).toBe(24);
    expect(stepFontSize(blockFontSize(2), -1)).toBe(20);
  });

  it('stops at both ends', () => {
    expect(stepFontSize(48, 1)).toBeNull();
    expect(stepFontSize(12, -1)).toBeNull();
  });
});
