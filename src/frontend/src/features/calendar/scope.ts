import type { ResetOccurrence, Scope } from './api';
import { fullDate } from './dates';

export const scopeNames: Record<Scope, string> = {
  occurrence: 'This occurrence',
  following: 'This and following occurrences',
  series: 'All occurrences',
};

/** One line of the warning: which occurrence, and what happens to it. */
export function resetLine(occurrence: ResetOccurrence): string {
  const day = fullDate(occurrence.occurrenceStart.slice(0, 10));
  return occurrence.deleted
    ? `${day}: you deleted this one, and it will be back.`
    : `${day}: “${occurrence.title}” will lose the changes made to it alone.`;
}
