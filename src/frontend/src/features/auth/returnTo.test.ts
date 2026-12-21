import { describe, expect, it } from 'vitest';
import { safeReturnPath, signInPath } from './returnTo';

describe('safeReturnPath', () => {
  it.each(['/', '/projects', '/projects/42?tab=notes#top'])(
    'accepts the path %s within the application',
    (path) => {
      expect(safeReturnPath(path)).toBe(path);
    },
  );

  it.each([
    null,
    undefined,
    '',
    'projects',
    '//evil.example',
    '//evil.example/path',
    'https://evil.example',
    'http://evil.example/',
    'javascript:alert(1)',
    '/\\evil.example',
    '/path\\with-backslash',
    '/line\nbreak',
    '/tab\there',
    '\u0000/x',
    '/sign-in',
    '/sign-in?returnTo=/x',
    '/register',
    '/register#top',
  ])('replaces %j with the home page', (requested) => {
    expect(safeReturnPath(requested)).toBe('/');
  });

  it('does not mistake a path that only starts with the name of an authentication page', () => {
    expect(safeReturnPath('/sign-in-help')).toBe('/sign-in-help');
    expect(safeReturnPath('/registered')).toBe('/registered');
  });
});

describe('signInPath', () => {
  it('keeps the page to return to in the query, encoded', () => {
    expect(signInPath('/projects?a=1&b=2')).toBe(
      '/sign-in?returnTo=%2Fprojects%3Fa%3D1%26b%3D2',
    );
  });

  it('needs no parameter for the home page, and ignores an unsafe path', () => {
    expect(signInPath('/')).toBe('/sign-in');
    expect(signInPath('//evil.example')).toBe('/sign-in');
  });
});
