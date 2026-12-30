import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { EMPTY, Observable, expand, map, reduce } from 'rxjs';
import { environment } from 'shared-ui';
import { CellValue } from '../shared/fin.models';

// Financial service (port 5560): {financialApiUrl}api/financial/{screen}

/** The key figures and charts of a screen; each screen has its own (LedgerSummaries in the service). null = not known. */
// eslint-disable-next-line @typescript-eslint/no-explicit-any
export type Summary = Record<string, any>;

/** One field of the add / edit form. */
export interface FieldDto {
  key: string;
  label: string;
  type: 'Text' | 'Money' | 'Number' | 'Int' | 'Percent' | 'Date' | 'DateTime';
  required: boolean;
  options: string[] | null;
  default: CellValue;
  readOnly: boolean;
}

export type RowDto = Record<string, unknown> & { key: string };

export interface ScreenDto {
  slug: string;
  currency: string;
  total: number;
  pageSize: number;
  rows: RowDto[];
  fields: FieldDto[];
  /** Why rows can't be added, changed or deleted on this screen; null = they can */
  refusals: { add: string | null; edit: string | null; remove: string | null };
  summary: Summary;
  /** Amounts left out because their currency has no exchange rate */
  unconverted: { currency: string; count: number }[];
}

export interface ScheduleDto {
  assetId: string;
  assetName: string | null;
  problem: string | null;
  years: { year: number; opening: number; depreciation: number; accumulated: number; closing: number }[];
}

export interface RunDto {
  id: string;
  name: string;
  slug: string;
  period: string;
  format: 'PDF' | 'XLSX' | 'CSV';
  generatedOn: string;
  generatedBy: string | null;
  fileName: string | null;
  status: string;
}

export interface ReportScheduleDto {
  id: string;
  name: string;
  frequency: string;
  recipients: string[];
  format: 'PDF' | 'XLSX' | 'CSV';
  nextRun: string;
}

export interface ImportDto {
  added: number;
  updated: number;
  unchanged: number;
  errors: { row: number; key: string | null; messages: string[] }[];
}

export type Query = Record<string, string | number | undefined>;

/** The most rows the service sends at once */
const PAGE = 5000;

@Injectable({ providedIn: 'root' })
export class FinApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.financialApiUrl}api/financial/`;

  private params(query: Query): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(query)) if (v !== undefined && v !== '') p = p.set(k, String(v));
    return p;
  }

  private rowUrl(slug: string, key: string): string {
    return `${this.base}${slug}/rows/${encodeURIComponent(key)}`;
  }

  /** A screen with all its rows: they are searched, filtered and sorted in the page. */
  screen(slug: string, query: Query): Observable<ScreenDto> {
    const page = (n: number) => this.http.get<ScreenDto>(`${this.base}${slug}`, { params: this.params({ ...query, page: n, pageSize: PAGE }) });
    let n = 1;
    return page(1).pipe(
      expand((d) => (n * PAGE < d.total ? page(++n) : EMPTY)),
      reduce((all, d) => ({ ...all, rows: [...all.rows, ...d.rows] }))
    );
  }

  add(slug: string, body: Record<string, CellValue>): Observable<RowDto> {
    return this.http.post<RowDto>(`${this.base}${slug}/rows`, body);
  }

  edit(slug: string, key: string, body: Record<string, CellValue>): Observable<RowDto> {
    return this.http.put<RowDto>(this.rowUrl(slug, key), body);
  }

  remove(slug: string, key: string): Observable<void> {
    return this.http.delete<void>(this.rowUrl(slug, key));
  }

  import(slug: string, rows: Record<string, CellValue>[]): Observable<ImportDto> {
    return this.http.post<ImportDto>(`${this.base}${slug}/import`, { rows });
  }

  /** Year by year depreciation of the most valuable asset with this method */
  depreciation(method: string, site?: string): Observable<ScheduleDto> {
    return this.http.get<ScheduleDto>(`${this.base}depreciation-method/schedule`, { params: this.params({ method, site }) });
  }

  // ----- reports

  runs(): Observable<RunDto[]> {
    return this.http.get<RunDto[]>(`${this.base}reports/runs`, { params: this.params({ limit: 500 }) });
  }

  run(body: Record<string, unknown>): Observable<RunDto> {
    return this.http.post<RunDto>(`${this.base}reports/runs`, body);
  }

  file(id: string): Observable<Blob> {
    return this.http.get(`${this.base}reports/runs/${id}/file`, { responseType: 'blob' });
  }

  preview(id: string): Observable<{ columns: string[]; rows: string[][] }> {
    return this.http.get<{ columns: string[]; rows: string[][] }>(`${this.base}reports/runs/${id}/preview`);
  }

  schedules(): Observable<ReportScheduleDto[]> {
    return this.http.get<ReportScheduleDto[]>(`${this.base}reports/schedules`);
  }

  addSchedule(body: Record<string, unknown>): Observable<ReportScheduleDto> {
    return this.http.post<ReportScheduleDto>(`${this.base}reports/schedules`, body);
  }

  removeSchedule(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}reports/schedules/${id}`).pipe(map(() => undefined));
  }
}

/** What to tell the user about a failed request. */
export function failureText(err: unknown, fallback: string): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  if (err.status === 0) return `${fallback} The Financial service is not reachable.`;
  if (err.status === 401) return 'Sign in to continue.';
  const body = err.error as { message?: string; errors?: Record<string, string[]> } | Blob | string | null;
  if (body && typeof body === 'object' && !(body instanceof Blob)) {
    const messages = Object.values(body.errors ?? {}).flat();
    if (messages.length) return `${messages.join('. ')}.`;
    if (body.message) return body.message;
  }
  return err.status === 403 ? 'Your role does not allow this.' : fallback;
}
