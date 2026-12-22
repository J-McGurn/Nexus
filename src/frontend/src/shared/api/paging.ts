import { asCount, asRecord } from './parse';

/** One page of a list, as the API returns it. */
export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export function parsePaged<T>(
  parseItem: (value: unknown) => T,
): (body: unknown) => Paged<T> {
  return (body) => {
    const { items, page, pageSize, totalCount } = asRecord(body);
    if (!Array.isArray(items)) throw new Error('The list has no items.');
    return {
      items: items.map(parseItem),
      page: asCount(page),
      pageSize: asCount(pageSize),
      totalCount: asCount(totalCount),
    };
  };
}

export function totalPages(paged: {
  totalCount: number;
  pageSize: number;
}): number {
  return Math.max(1, Math.ceil(paged.totalCount / Math.max(1, paged.pageSize)));
}
