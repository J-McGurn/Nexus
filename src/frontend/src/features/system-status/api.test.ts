import { describe, expect, it } from 'vitest';
import { parseHealthReport } from './api';

describe('parseHealthReport', () => {
  it('accepts the shape returned by the health endpoint', () => {
    expect(
      parseHealthReport({ status: 'Healthy', checks: { database: 'Healthy' } }),
    ).toEqual({
      status: 'Healthy',
      checks: { database: 'Healthy' },
    });
  });

  it.each([
    ['null', null],
    ['a string', 'Healthy'],
    ['a missing status', { checks: {} }],
    ['a non-string status', { status: 1, checks: {} }],
    ['missing checks', { status: 'Healthy' }],
    ['null checks', { status: 'Healthy', checks: null }],
    [
      'a non-string check value',
      { status: 'Healthy', checks: { database: 1 } },
    ],
  ])('rejects %s', (_name, body) => {
    expect(() => parseHealthReport(body)).toThrow();
  });
});
