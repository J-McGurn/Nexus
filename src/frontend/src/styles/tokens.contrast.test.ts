/// <reference types="node" />
import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';

type Scheme = 'light' | 'dark';

interface Rule {
  selector: string;
  declarations: Map<string, string>;
}

/** Reads the flat rules in tokens.css. The file has no nested rules, so this is enough. */
function parseRules(css: string): Rule[] {
  const withoutComments = css.replace(/\/\*[\s\S]*?\*\//g, '');
  const rules: Rule[] = [];
  for (const match of withoutComments.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    const declarations = new Map<string, string>();
    for (const declaration of (match[2] ?? '').split(';')) {
      const separator = declaration.indexOf(':');
      if (separator === -1) continue;
      declarations.set(
        declaration.slice(0, separator).trim(),
        declaration.slice(separator + 1).trim(),
      );
    }
    rules.push({ selector: (match[1] ?? '').trim(), declarations });
  }
  return rules;
}

// Vitest is configured with css: false, which empties CSS imports, so the file is read directly, relative to the frontend folder where the tests run.
const rules = parseRules(readFileSync('src/styles/tokens.css', 'utf8'));

function rule(selector: string): Rule {
  const found = rules.find((candidate) => candidate.selector === selector);
  if (!found) throw new Error(`tokens.css has no rule for ${selector}.`);
  return found;
}

const accents = rules
  .map((candidate) => /^:root\[data-accent='(\w+)'\]$/.exec(candidate.selector))
  .flatMap((match) => (match?.[1] ? [match[1]] : []));

/** The colour a token has in a scheme, for the default accent or a named one. */
function resolve(
  name: string,
  scheme: Scheme,
  accent: string | undefined,
): string {
  const accentRule = accent ? rule(`:root[data-accent='${accent}']`) : null;
  const value =
    accentRule?.declarations.get(name) ?? rule(':root').declarations.get(name);
  if (value === undefined) throw new Error(`${name} is not defined.`);

  const reference = /^var\((--[\w-]+)\)$/.exec(value);
  if (reference?.[1]) return resolve(reference[1], scheme, accent);

  const pair =
    /^light-dark\(\s*(#[0-9a-f]{6})\s*,\s*(#[0-9a-f]{6})\s*\)$/i.exec(value);
  if (pair?.[1] && pair[2]) return scheme === 'light' ? pair[1] : pair[2];

  if (/^#[0-9a-f]{6}$/i.test(value)) return value;
  throw new Error(`${name} is ${value}, which this test cannot read.`);
}

function luminance(hex: string): number {
  const [red, green, blue] = [1, 3, 5].map((start) => {
    const channel = parseInt(hex.slice(start, start + 2), 16) / 255;
    return channel <= 0.04045
      ? channel / 12.92
      : ((channel + 0.055) / 1.055) ** 2.4;
  }) as [number, number, number];
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
}

function contrast(first: string, second: string): number {
  const [lighter, darker] = [luminance(first), luminance(second)].sort(
    (a, b) => b - a,
  ) as [number, number];
  return (lighter + 0.05) / (darker + 0.05);
}

/** [foreground, background] token pairs that must reach at least 4.5:1 (WCAG 1.4.3, text). */
const textPairs: [string, string][] = [
  ['--color-text', '--color-background'],
  ['--color-text', '--color-surface'],
  ['--color-text', '--color-surface-muted'],
  ['--color-text', '--color-accent-subtle'],
  ['--color-text-muted', '--color-background'],
  ['--color-text-muted', '--color-surface'],
  ['--color-text-muted', '--color-surface-muted'],
  ['--color-accent', '--color-background'],
  ['--color-accent', '--color-surface'],
  ['--color-accent', '--color-surface-muted'],
  ['--color-on-accent', '--color-accent'],
  ['--color-on-accent', '--color-accent-hover'],
  ['--color-success', '--color-background'],
  ['--color-success', '--color-surface'],
  ['--color-danger', '--color-background'],
  ['--color-danger', '--color-surface'],
  // Priority 2.
  ['--color-warning', '--color-surface'],
  // The label of the destructive button.
  ['--color-surface', '--color-danger'],
];

/** Pairs that must reach at least 3:1 (WCAG 1.4.11, control boundaries, focus indicators and icons). */
const graphicPairs: [string, string][] = [
  ['--color-border', '--color-background'],
  ['--color-border', '--color-surface'],
  ['--color-focus', '--color-background'],
  ['--color-focus', '--color-surface'],
  ['--color-focus', '--color-surface-muted'],
  ['--color-accent', '--color-background'],
  ['--color-accent', '--color-surface'],
  // The fill of a progress bar against its track.
  ['--color-accent', '--color-surface-muted'],
];

describe('design token contrast', () => {
  it('defines the accent presets', () => {
    expect(accents).toEqual(['teal', 'violet', 'rose']);
  });

  const schemes: Scheme[] = ['light', 'dark'];
  const variants = [undefined, ...accents];

  for (const scheme of schemes) {
    for (const accent of variants) {
      const label = `${scheme} scheme, ${accent ?? 'default'} accent`;

      it(`meets 4.5:1 for text pairs in the ${label}`, () => {
        for (const [foreground, background] of textPairs) {
          const ratio = contrast(
            resolve(foreground, scheme, accent),
            resolve(background, scheme, accent),
          );
          expect(
            ratio,
            `${foreground} on ${background} is ${ratio.toFixed(2)}:1`,
          ).toBeGreaterThanOrEqual(4.5);
        }
      });

      it(`meets 3:1 for borders, focus and accent fills in the ${label}`, () => {
        for (const [foreground, background] of graphicPairs) {
          const ratio = contrast(
            resolve(foreground, scheme, accent),
            resolve(background, scheme, accent),
          );
          expect(
            ratio,
            `${foreground} against ${background} is ${ratio.toFixed(2)}:1`,
          ).toBeGreaterThanOrEqual(3);
        }
      });
    }
  }

  const presets = [
    'blue',
    'teal',
    'violet',
    'rose',
    'amber',
    'green',
    'slate',
    'orange',
  ];

  for (const scheme of schemes) {
    it(`keeps every calendar colour legible in the ${scheme} scheme`, () => {
      for (const preset of presets) {
        const token = (part: string) => `--color-cal-${preset}-${part}`;
        const pairs: [string, string, number][] = [
          // An entry's text, and the muted text of a completed one.
          [token('ink'), token('tint'), 4.5],
          // The bar on an entry, and the dot and checkbox on the page.
          [token('edge'), token('tint'), 3],
          [token('edge'), '--color-surface', 3],
          [token('edge'), '--color-surface-muted', 3],
        ];
        for (const [foreground, background, minimum] of pairs) {
          const ratio = contrast(
            resolve(foreground, scheme, undefined),
            resolve(background, scheme, undefined),
          );
          expect(
            ratio,
            `${foreground} on ${background} is ${ratio.toFixed(2)}:1`,
          ).toBeGreaterThanOrEqual(minimum);
        }
      }
    });
  }
});
