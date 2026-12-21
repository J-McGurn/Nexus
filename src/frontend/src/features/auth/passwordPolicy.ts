/**
 * The password length rules, which the server enforces. They are checked here only so that the user gets an
 * answer without a round trip. Length is `string.length` (UTF-16 code units), as on the server.
 *
 * The password fields never carry the HTML `maxlength` attribute, because a browser silently cuts typed and
 * pasted text at that length. An over-long password is reported as an error instead, and is never altered.
 */
export const passwordMinLength = 12;
export const passwordMaxLength = 128;

/** Why the password is not acceptable, or null when its length is. */
export function passwordLengthProblem(password: string): string | null {
  if (password.length < passwordMinLength) {
    return `The password must be at least ${passwordMinLength} characters.`;
  }
  if (password.length > passwordMaxLength) {
    return `The password must be at most ${passwordMaxLength} characters.`;
  }
  return null;
}
