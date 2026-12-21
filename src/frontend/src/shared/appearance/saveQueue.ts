import type { Appearance } from './appearance';

/**
 * Saves appearance changes one at a time, in order, and only ever the newest. While one save is running, further
 * changes replace each other, so a quick series of changes costs at most two requests and the last one always wins.
 */
export function createSaveQueue(
  save: (appearance: Appearance) => Promise<void>,
  onResult: (succeeded: boolean) => void,
) {
  let latest: Appearance | null = null;
  let running = false;

  async function run() {
    running = true;
    while (latest) {
      const next = latest;
      latest = null;
      try {
        await save(next);
        onResult(true);
      } catch {
        onResult(false);
      }
    }
    running = false;
  }

  return {
    save(appearance: Appearance) {
      latest = appearance;
      if (!running) void run();
    },
  };
}
