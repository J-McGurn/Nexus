/** Small checks for the parsers of untrusted response bodies. Each throws when the shape is wrong. */
export function asRecord(value: unknown): Record<string, unknown> {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    throw new Error('The response is not an object.');
  }
  return value as Record<string, unknown>;
}

export function asString(value: unknown): string {
  if (typeof value !== 'string') throw new Error('A text value is missing.');
  return value;
}

export function asNullableString(value: unknown): string | null {
  return value === null ? null : asString(value);
}

export function asCount(value: unknown): number {
  if (typeof value !== 'number' || !Number.isInteger(value) || value < 0) {
    throw new Error('A number is missing.');
  }
  return value;
}

export function asOneOf<T extends string>(
  value: unknown,
  allowed: readonly T[],
): T {
  if (!allowed.includes(value as T)) {
    throw new Error('A value is not one of the expected ones.');
  }
  return value as T;
}
