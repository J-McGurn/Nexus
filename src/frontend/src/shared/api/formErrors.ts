import { ApiError } from './http';

/** The `code` of the answer to an update whose record changed since it was read. */
export const conflictCode = 'concurrency_conflict';

export interface FormFailure {
  /** The first message for each field that the server named. */
  fields: Partial<Record<string, string>>;
  /** A problem that belongs to no single field. */
  form: string | null;
  /** The record was changed elsewhere since the form read it. */
  conflict: boolean;
}

export function toFormFailure(
  error: unknown,
  knownFields: readonly string[],
): FormFailure {
  if (error instanceof ApiError) {
    if (error.code === conflictCode) {
      return { fields: {}, form: null, conflict: true };
    }
    const fields: Partial<Record<string, string>> = {};
    let form: string | null = null;
    for (const [field, messages] of Object.entries(error.fieldErrors)) {
      if (knownFields.includes(field)) fields[field] = messages[0];
      else form = messages[0] ?? form;
    }
    if (Object.keys(fields).length === 0 && form === null) form = error.message;
    return { fields, form, conflict: false };
  }
  return { fields: {}, form: 'Something went wrong.', conflict: false };
}
