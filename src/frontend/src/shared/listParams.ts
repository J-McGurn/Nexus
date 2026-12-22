/** Reading and changing the filters, sort and page of a list, which live in the address's query string. */

/** A value that is not one of the allowed ones gives the fallback, so a hand-edited address cannot break a page. */
export function readChoice<T extends string>(
  params: URLSearchParams,
  name: string,
  allowed: readonly T[],
  fallback: T,
): T {
  const value = params.get(name) as T | null;
  return value !== null && allowed.includes(value) ? value : fallback;
}

export function readPage(params: URLSearchParams): number {
  const value = params.get('page') ?? '';
  return /^[1-9]\d{0,8}$/.test(value) ? Number(value) : 1;
}

/**
 * The query string after some changes. A null value removes the parameter. Any change other than to the page
 * itself goes back to the first page.
 */
export function changeParams(
  params: URLSearchParams,
  changes: Record<string, string | null>,
): URLSearchParams {
  const next = new URLSearchParams(params);
  if (!('page' in changes)) next.delete('page');
  for (const [name, value] of Object.entries(changes)) {
    if (value === null || value === '') next.delete(name);
    else next.set(name, value);
  }
  return next;
}
