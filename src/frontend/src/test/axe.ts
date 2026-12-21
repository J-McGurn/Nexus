import axe from 'axe-core';
import { expect } from 'vitest';

interface AuditOptions {
  /** Set for a fragment that is not a whole page, which has no landmarks of its own. */
  fragment?: boolean;
}

/**
 * Runs the axe-core accessibility rules on the rendered content and fails with one readable line
 * per violation. Colour contrast is not checked here, because jsdom does not apply CSS. The
 * design tokens are checked for contrast separately, in `styles/tokens.contrast.test.ts`.
 */
export async function expectNoAccessibilityViolations({
  fragment = false,
}: AuditOptions = {}) {
  const results = await axe.run(document.body, {
    rules: {
      'color-contrast': { enabled: false },
      region: { enabled: !fragment },
    },
  });

  expect(
    results.violations.map(
      (violation) =>
        `${violation.id}: ${violation.help} (${violation.nodes
          .map((node) => node.target.join(' '))
          .join(', ')})`,
    ),
  ).toEqual([]);
}
