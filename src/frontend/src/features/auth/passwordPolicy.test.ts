import { describe, expect, it } from 'vitest';
import {
  passwordLengthProblem,
  passwordMaxLength,
  passwordMinLength,
} from './passwordPolicy';

describe('passwordLengthProblem', () => {
  it('states the agreed limits', () => {
    expect(passwordMinLength).toBe(12);
    expect(passwordMaxLength).toBe(128);
  });

  it('accepts the shortest and the longest allowed, with no composition rules', () => {
    expect(passwordLengthProblem('a'.repeat(12))).toBeNull();
    expect(passwordLengthProblem('a'.repeat(128))).toBeNull();
    expect(passwordLengthProblem(' '.repeat(12))).toBeNull();
  });

  it('rejects one character too few or too many, naming the rule', () => {
    expect(passwordLengthProblem('a'.repeat(11))).toBe(
      'The password must be at least 12 characters.',
    );
    expect(passwordLengthProblem('a'.repeat(129))).toBe(
      'The password must be at most 128 characters.',
    );
  });

  it('counts UTF-16 code units, as the server does', () => {
    expect(passwordLengthProblem('\u{1F600}'.repeat(64))).toBeNull();
    expect(passwordLengthProblem('\u{1F600}'.repeat(65))).not.toBeNull();
  });
});
