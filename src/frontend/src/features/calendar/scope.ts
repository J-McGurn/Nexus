import type { Scope } from './api';

export const scopeNames: Record<Scope, string> = {
  occurrence: 'This occurrence',
  following: 'This and following occurrences',
  series: 'All occurrences',
};

/**
 * What a change to more than one occurrence does to those that were changed or deleted on their own, or null when it
 * leaves them alone. A new time resets them; a new date or rule resets those it no longer matches.
 */
export function resetWarning(
  scope: Scope,
  exceptions: number,
  change: { time: boolean; dates: boolean },
): string | null {
  if (scope === 'occurrence' || exceptions === 0) return null;
  if (!change.time && !change.dates) return null;
  const which =
    scope === 'following'
      ? 'individually changed occurrences from this one on'
      : exceptions === 1
        ? 'the 1 individually changed occurrence'
        : `the ${exceptions} individually changed occurrences`;
  return change.time
    ? `This resets ${which} to the series.`
    : `Of ${which}, any that no longer fall on a repeat date are reset to the series.`;
}
