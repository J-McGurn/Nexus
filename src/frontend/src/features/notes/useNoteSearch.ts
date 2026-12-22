import { useEffect, useState } from 'react';
import { searchNotes, type SearchHit } from './api';

export const searchDelayMs = 300;

export interface SearchResults {
  query: string;
  hits: ReadonlyMap<string, SearchHit>;
  total: number;
}

/**
 * Searches as the user types, after a pause. An answer to an older query is dropped. `beforeSearch` saves what is
 * unsaved, so that a search finds what the user has just written.
 */
export function useNoteSearch(
  text: string,
  beforeSearch: () => Promise<unknown>,
) {
  const query = text.trim();
  const [answer, setAnswer] = useState<{
    query: string;
    results: SearchResults | null;
    error: string | null;
  } | null>(null);

  useEffect(() => {
    if (!query) return;
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        await beforeSearch();
        const page = await searchNotes(query, controller.signal);
        if (controller.signal.aborted) return;
        setAnswer({
          query,
          results: {
            query,
            hits: new Map(page.items.map((hit) => [hit.id, hit])),
            total: page.totalCount,
          },
          error: null,
        });
      } catch (error) {
        if (controller.signal.aborted) return;
        setAnswer({
          query,
          results: null,
          error: error instanceof Error ? error.message : 'The search failed.',
        });
      }
    }, searchDelayMs);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [query, beforeSearch]);

  const current = query && answer?.query === query ? answer : null;
  return {
    query,
    /** While a newer query is on its way, the last results stay on screen. */
    results: query ? (answer?.results ?? null) : null,
    searching: query !== '' && current === null,
    error: current?.error ?? null,
  };
}
