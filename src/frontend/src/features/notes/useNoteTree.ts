import { useCallback, useEffect, useRef, useState } from 'react';
import { getTree, type NoteTree } from './api';

/**
 * The tree, read again after each change. `reload` resolves with what it read, so that a change can be described.
 * A read that is overtaken by a later one is ignored.
 */
export function useNoteTree() {
  const [state, setState] = useState<{
    tree: NoteTree | null;
    error: string | null;
  }>({ tree: null, error: null });
  const latest = useRef(0);

  const reload = useCallback(async (): Promise<NoteTree | null> => {
    latest.current += 1;
    const request = latest.current;
    try {
      const tree = await getTree();
      if (request === latest.current) setState({ tree, error: null });
      return tree;
    } catch (error) {
      if (request === latest.current) {
        setState((current) => ({
          ...current,
          error:
            error instanceof Error
              ? error.message
              : 'The notes could not be loaded.',
        }));
      }
      return null;
    }
  }, []);

  useEffect(() => {
    void reload();
  }, [reload]);

  return { ...state, reload };
}
