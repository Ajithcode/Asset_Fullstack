import { HttpErrorResponse, HttpParams } from '@angular/common/http';
import { environment } from '../../../../environments/environment';

/**
 * Movement & Custody service (A360.MovementCustody.Api, port 5510). Every page of this module calls it through
 * `${MC_API}<resource>`, e.g. `${MC_API}current-locations`. The auth interceptor adds the signed-in user's token.
 */
export const MC_API = `${environment.movementCustodyApiUrl}api/`;

/** Query values the service reads (empty ones are left out), with the tenant's clientId. */
export function mcParams(extra: Record<string, string | number | boolean | null | undefined> = {}): HttpParams {
  let params = new HttpParams().set('clientId', environment.clientId);
  for (const [key, value] of Object.entries(extra)) {
    if (value !== null && value !== undefined && value !== '') params = params.set(key, String(value));
  }
  return params;
}

/** Readable message from an API error: ProblemDetails, validation errors, `{ message }` or plain text. */
export function mcError(err: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  if (err.status === 0) return 'Cannot reach the Movement & Custody service. Check that the backend is running.';
  if (err.status === 403) return 'You do not have permission to do this.';
  const body = err.error as unknown;
  if (typeof body === 'string' && body.trim()) return body;
  if (body && typeof body === 'object') {
    const b = body as { errors?: Record<string, string[] | string>; detail?: string; title?: string; message?: string };
    if (b.errors && typeof b.errors === 'object') {
      const first = Object.values(b.errors).flat()[0];
      if (first) return String(first);
    }
    if (b.message) return b.message;
    if (b.detail) return b.detail;
    if (b.title) return b.title;
  }
  return fallback;
}

/** File download from an export endpoint: saves the response under the server's file name (or the fallback). */
export function mcSaveFile(blob: Blob, contentDisposition: string | null, fallbackName: string): void {
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(contentDisposition ?? '');
  const name = match ? decodeURIComponent(match[1]) : fallbackName;
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}
