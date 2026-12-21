/**
 * Static demo: there is no Asset API. Services return static data, so errors only come from the demo itself
 * (e.g. a validation error thrown with `throwError(() => new Error('...'))`).
 */

/** Readable message from a demo error (an Error, a string or an object with a message), else the fallback. */
export function apiErrorMessage(err: unknown, fallback = 'Request failed. Please try again.'): string {
  if (typeof err === 'string' && err.trim()) return err;
  if (err instanceof Error && err.message) return err.message;
  if (err && typeof err === 'object') {
    const body = err as { message?: unknown; detail?: unknown; title?: unknown };
    for (const value of [body.message, body.detail, body.title]) {
      if (typeof value === 'string' && value.trim()) return value;
    }
  }
  return fallback;
}
