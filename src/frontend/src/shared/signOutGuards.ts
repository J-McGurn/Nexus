/*
 * What has to happen around signing out, for a feature that holds unsaved work or private data in the browser. A
 * feature registers itself, so that the account menu does not depend on any of them.
 */

export interface SignOutGuard {
  /** Saves what it can. Resolves to true when something could not be saved. */
  beforeSignOut: (accountId: string) => Promise<boolean>;
  /** Removes what must not stay behind. */
  signedOut: (accountId: string) => void;
}

const guards = new Set<SignOutGuard>();

export function registerSignOutGuard(guard: SignOutGuard) {
  guards.add(guard);
}

/** Whether signing out now would leave work that the server does not have. */
export async function saveBeforeSignOut(accountId: string): Promise<boolean> {
  const unsaved = await Promise.all(
    [...guards].map((guard) => guard.beforeSignOut(accountId)),
  );
  return unsaved.some(Boolean);
}

export function finishSignOut(accountId: string) {
  for (const guard of guards) guard.signedOut(accountId);
}
