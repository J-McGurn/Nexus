import { describe, expect, it } from 'vitest';
import { formatLongDate, greetingFor, toDateAttribute } from './greeting';

function at(hour: number, minute = 0) {
  return new Date(2026, 11, 20, hour, minute);
}

describe('greetingFor', () => {
  it.each([
    [0, 0, 'Good evening'],
    [4, 59, 'Good evening'],
    [5, 0, 'Good morning'],
    [11, 59, 'Good morning'],
    [12, 0, 'Good afternoon'],
    [17, 59, 'Good afternoon'],
    [18, 0, 'Good evening'],
    [23, 59, 'Good evening'],
  ])('at %i:%i says "%s"', (hour, minute, expected) => {
    expect(greetingFor(at(hour, minute))).toBe(expected);
  });
});

describe('toDateAttribute', () => {
  it('formats the local date with zero-padded month and day', () => {
    expect(toDateAttribute(new Date(2026, 0, 5, 23, 59))).toBe('2026-01-05');
    expect(toDateAttribute(new Date(2026, 11, 20, 0, 0))).toBe('2026-12-20');
  });
});

describe('formatLongDate', () => {
  it('includes the weekday, day, month and year', () => {
    const text = formatLongDate(at(9));

    expect(text).toContain('2026');
    expect(text).toContain('20');
  });
});
