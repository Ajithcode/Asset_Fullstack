import { HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, concatMap, from, map, of, toArray } from 'rxjs';
import { environment } from 'shared-ui';

/** Base URL of a Shared Platform engine, e.g. platformApi('calendar-engine') + '/holidays'. */
export const platformApi = (engine: string): string => `${environment.sharedPlatformApiUrl}api/${engine}`;

/** Readable message for a failed call: first validation error, the server's `message`, or the status. */
export function platformError(err: unknown): string {
  if (!(err instanceof HttpErrorResponse)) return 'Something went wrong.';
  if (err.status === 0) return 'The Shared Platform service could not be reached.';
  const body = err.error;
  if (body?.errors && typeof body.errors === 'object') {
    const first = Object.values(body.errors as Record<string, string[]>).flat()[0];
    if (first) return first;
  }
  if (typeof body?.message === 'string') {
    const issue = Array.isArray(body.issues) ? (body.issues as { severity: string; message: string }[]).find((i) => i.severity === 'Error') : undefined;
    return issue ? `${body.message} ${issue.message}` : body.message;
  }
  if (err.status === 401) return 'Sign in again to continue.';
  if (err.status === 404) return 'Record not found. It may have been deleted.';
  return `Request failed (${err.status}).`;
}

/** One call per row, one after another, going on after a refusal; gives the refusals as "name: reason". */
export function batch<T>(rows: T[], name: (row: T) => string, call: (row: T) => Observable<unknown>): Observable<string[]> {
  return from(rows).pipe(
    concatMap((row) => call(row).pipe(map(() => ''), catchError((e) => of(`${name(row)}: ${platformError(e)}`)))),
    toArray(), map((results) => results.filter(Boolean)));
}

/** "3 items imported", and the first refusal when there were any. */
export function batchText(total: number, refused: string[], did: string): string {
  return `${total - refused.length} ${did}` + (refused.length ? `; ${refused.length} refused – ${refused[0]}` : '');
}
