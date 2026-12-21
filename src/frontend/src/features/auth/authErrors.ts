import { ApiError } from '../../shared/api/http';

/** Messages for the parts of a form. `form` is for a problem that belongs to none of the fields. */
export interface FormErrors {
  form?: string;
  email?: string;
  password?: string;
}

/**
 * Turns a failed sign-in or registration into messages. A wrong password and an unknown account get the same
 * message, as they do from the server, so the form does not reveal which addresses have accounts. (Registration
 * does say that an address is taken. That is a documented limitation of this version.)
 */
export function toFormErrors(error: unknown): FormErrors {
  if (!(error instanceof ApiError)) {
    return { form: 'Something went wrong. Try again.' };
  }

  switch (error.status) {
    case null:
      return {
        form: 'NEXUS could not be reached. Check your connection and try again.',
      };
    case 401:
      return { form: 'The email address or password is not correct.' };
    case 404:
      return { form: 'Registration is not available.' };
    case 409:
      return { email: 'An account with this email address already exists.' };
    case 429:
      return { form: 'Too many attempts. Wait a while and try again.' };
    case 400: {
      const email = error.fieldErrors.email?.[0];
      const password = error.fieldErrors.password?.[0];
      if (email || password) return { email, password };
      return { form: error.message };
    }
    default:
      return { form: 'Something went wrong on the server. Try again later.' };
  }
}
