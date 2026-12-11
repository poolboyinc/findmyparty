import { ApiError } from './api.ts';
import { errorText } from './errorText.ts';

// What to say when signing in or signing up fails. Pure, tested in services/__tests__/authErrorText.test.mjs.

/** A refused login is a wrong email or password; a lockout, no connection and the rest keep their own sentence. */
export function loginErrorText(error: unknown): string {
  if (error instanceof ApiError && error.status === 401) return 'Wrong email or password.';
  return errorText(error);
}

/** A code the app words itself (e.g. `name_not_allowed`), from a problem body or a list of `{ code }`. */
function knownCode(error: ApiError): string | null {
  if (error.code) return error.code;
  if (!Array.isArray(error.data)) return null;
  for (const item of error.data as unknown[]) {
    const code: unknown = item && typeof item === 'object' ? (item as { code?: unknown }).code : null;
    if (code === 'name_not_allowed') return code;
  }
  return null;
}

/** ASP.NET Identity answers a refused sign-up with a list of `{ code, description }`. */
function firstDescription(data: unknown): string | null {
  if (!Array.isArray(data)) return null;
  for (const item of data) {
    const description: unknown = item && typeof item === 'object' ? (item as { description?: unknown }).description : null;
    if (typeof description === 'string' && description.trim()) return description.trim();
  }
  return null;
}

export function registerErrorText(error: unknown): string {
  if (error instanceof ApiError && error.status === 400) {
    const code = knownCode(error);
    if (code) return errorText(new ApiError(error.kind, error.message, error.status, code, error.data));
    return firstDescription(error.data) ?? 'Could not create the account. Check the email and password.';
  }
  return errorText(error);
}

/**
 * Signing in with Apple or Google. The server's reasons (no connection, an email that already has a
 * password account) keep their sentence; anything else, including a fault in the provider's own
 * sign-in, names the provider.
 */
export function externalErrorText(provider: 'Apple' | 'Google', error: unknown): string {
  if (error instanceof ApiError && (error.code || error.kind === 'offline' || error.kind === 'rate_limited' || error.kind === 'server')) {
    return errorText(error);
  }
  return `Could not sign in with ${provider}. Try again.`;
}
