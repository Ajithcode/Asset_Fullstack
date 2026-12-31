import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import { DateScopeService, SiteScopeService, environment, isMockMode } from 'shared-ui';
import { Toast } from '../kit';

/** True when the screens work against the Audit & Compliance service (config.json dataMode "api"); false = the sales demo. */
export const LIVE = !isMockMode();

const ROOT = `${environment.auditComplianceApiUrl}api/audit-compliance/`;
/** The most rows the service sends at once is 5000; some registers send fewer, so the size it answers with counts. */
const MAX_PAGE = 5000;

export type Query = Record<string, string | number | boolean | null | undefined>;
interface Paged<T> { rows: T[]; total: number; page: number; pageSize: number; }

/** Readable message for a failed call: the validation errors, the service's own message, or the status. */
export function apiErrorMessage(err: unknown): string {
  if (!(err instanceof HttpErrorResponse)) return err instanceof Error && err.message ? err.message : 'Something went wrong.';
  if (err.status === 0) return 'The Audit & Compliance service is unreachable.';
  if (err.status === 401) return 'Your session has expired. Please sign in again.';
  const body = err.error;
  if (body?.errors && typeof body.errors === 'object') {
    const all = Object.values(body.errors as Record<string, string[]>).flat();
    if (all.length) return all.slice(0, 3).join('. ');
  }
  if (typeof body?.message === 'string' && body.message) return body.message;
  if (err.status === 403) return 'You do not have permission to do this.';
  if (err.status === 404) return 'Record not found.';
  return `Request failed (${err.status}).`;
}

/** What an import did, and why rows were refused. */
export interface ImportResult { imported: number; failed: number; errors: { row: number; message: string }[]; }

export function importNote(file: string, r: ImportResult): string {
  const refused = r.failed ? `${r.failed} refused (row ${r.errors[0]!.row}: ${r.errors[0]!.message})` : '';
  return r.imported ? `${file} – ${r.imported} imported${refused && ', ' + refused}` : `Nothing imported from ${file}${refused && ' – ' + refused}`;
}

function params(query: Query): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(query)) if (v !== undefined && v !== null && v !== '' && v !== 'All') p = p.set(k, String(v));
  return p;
}

/** Audit & Compliance service calls, shared by every screen. Paths are relative to /api/audit-compliance/. */
@Injectable({ providedIn: 'root' })
export class AcApi {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  private readonly dates = inject(DateScopeService);
  private readonly sites = inject(SiteScopeService);
  private busy = false;

  get<T>(path: string, query: Query = {}): Promise<T> {
    return firstValueFrom(this.http.get<T>(ROOT + path, { params: params(query) }));
  }

  post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<T>(ROOT + path, body));
  }

  put<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.put<T>(ROOT + path, body));
  }

  delete(path: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(ROOT + path));
  }

  /** Every row of a list; the screens search, filter and page them themselves. */
  async all<T>(path: string, query: Query = {}): Promise<T[]> {
    const page = (n: number) => this.get<Paged<T> | T[]>(path, { ...query, page: n, pageSize: MAX_PAGE });
    const first = await page(1);
    if (Array.isArray(first)) return first;
    const rest = Array.from({ length: Math.max(0, Math.ceil(first.total / first.pageSize) - 1) }, (_, i) => page(i + 2));
    return [first, ...((await Promise.all(rest)) as Paged<T>[])].flatMap((p) => p.rows);
  }

  /** Saves a file the service makes (report, document, export) under this name. */
  async download(path: string, name: string, query: Query = {}): Promise<void> {
    await this.saveBlob(this.http.get(ROOT + path, { params: params(query), responseType: 'blob' }), name);
  }

  /** Exports exactly these rows of a register: `path` is its "…/export", `codes` their visible numbers. */
  async exportRows(path: string, name: string, codes: string[], query: Query = {}): Promise<void> {
    await this.saveBlob(this.http.post(ROOT + path, { codes }, { params: params(query), responseType: 'blob' }), name);
  }

  private async saveBlob(call: Observable<Blob>, name: string): Promise<void> {
    let file: Blob;
    try {
      file = await firstValueFrom(call);
    } catch (err) {
      throw await readable(err);
    }
    saveFile(file, name);
  }

  /** The header's site and date range as the service's site / from / to, for figures and exports it works out itself. */
  scope(): Query {
    const range = this.dates.range();
    return {
      site: this.sites.isAll() ? undefined : this.sites.label(),
      from: range && range[0] > 0 ? localDay(range[0]) : undefined,
      to: range && range[1] < 4e12 ? localDay(range[1] - 1) : undefined
    };
  }

  /** Sends a chosen file to the service (imports). */
  sendFile<T>(path: string, file: File, query: Query = {}): Promise<T> {
    const form = new FormData();
    form.append('file', file);
    return firstValueFrom(this.http.post<T>(ROOT + path, form, { params: params(query) }));
  }

  /** Stores a file in the Media service and returns its address. */
  async upload(file: File): Promise<string> {
    const form = new FormData();
    form.append('file', file);
    form.append('category', 'audit-compliance');
    const saved = await firstValueFrom(this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form));
    return saved.url;
  }

  /**
   * Runs one user action (save, post, delete …) and shows the message it returns, or why it failed. A second click
   * while the first is still running is ignored. Resolves true when the action went through.
   */
  async run(work: () => Promise<string | void>): Promise<boolean> {
    if (this.busy) return false;
    this.busy = true;
    try {
      const message = await work();
      if (message) this.toast.show(message);
      return true;
    } catch (err) {
      this.toast.show(apiErrorMessage(err));
      return false;
    } finally {
      this.busy = false;
    }
  }

  /** Loads something for the page; a failure is shown, not thrown. Resolves true when it was loaded. */
  async read(work: () => Promise<unknown>): Promise<boolean> {
    try {
      await work();
      return true;
    } catch (err) {
      this.toast.show(apiErrorMessage(err));
      return false;
    }
  }
}

/** A failed download carries its message as a file: read it back. */
async function readable(err: unknown): Promise<unknown> {
  if (!(err instanceof HttpErrorResponse) || !(err.error instanceof Blob)) return err;
  try {
    return new HttpErrorResponse({ status: err.status, statusText: err.statusText, url: err.url ?? undefined, error: JSON.parse(await err.error.text()) });
  } catch {
    return err;
  }
}

export function saveFile(file: Blob, name: string): void {
  const url = URL.createObjectURL(file);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}

/** Opens a stored file (Media service) in a new tab. */
export function openFile(url: string): void {
  window.open(url.startsWith('/') ? environment.mediaApiUrl.replace(/\/$/, '') + url : url, '_blank', 'noopener');
}

/** Replaces an array's content in place, so everything that imported it sees the new values. */
export function fill<T>(target: T[], rows: readonly T[]): void {
  target.splice(0, target.length, ...rows);
}

/** Different, non-empty values in alphabetical order, for pick lists made from the rows. */
export function distinct(values: readonly (string | null | undefined)[]): string[] {
  return [...new Set(values.filter((v): v is string => !!v))].sort((a, b) => a.localeCompare(b));
}

/** `row` over `defaults`, leaving out what the service doesn't know (null), so the screens' text fields stay text. */
export function withDefaults<T extends object>(defaults: T, row: object): T {
  return { ...defaults, ...Object.fromEntries(Object.entries(row).filter(([, v]) => v !== null && v !== undefined)) } as T;
}

const p2 = (n: number) => String(n).padStart(2, '0');

/** "2026-11-27" of a moment in the user's own time zone; a plain date stays as it is; '' when there is none. */
export function localDay(value: string | number | null | undefined): string {
  if (value === null || value === undefined || value === '') return '';
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}(T00:00:00(\.0+)?Z?)?$/.test(value)) return value.slice(0, 10);
  const d = new Date(value);
  return `${d.getFullYear()}-${p2(d.getMonth() + 1)}-${p2(d.getDate())}`;
}

/** "2026-11-27T10:24" of a moment in the user's own time zone; '' when there is none. */
export function localDateTime(value: string | number | null | undefined): string {
  if (value === null || value === undefined || value === '') return '';
  const d = new Date(value);
  return `${localDay(d.getTime())}T${p2(d.getHours())}:${p2(d.getMinutes())}`;
}

/** Today in the user's own time zone, "2026-11-27". */
export function today(): string {
  return localDay(Date.now());
}

/** `id` as one part of an address. */
export const seg = encodeURIComponent;
