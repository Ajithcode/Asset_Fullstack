import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast, dateLabel, dateTimeLabel, num } from '../../kit';
import { platformApi, platformError } from '../../shared/platform-api';

export const REP_API = platformApi('reporting-engine');

/* ===== What the server answers ===== */

export interface ApiPage<T> { items: T[]; total: number; page: number; pages: number }

export interface ApiColumn { key: string; label: string; type: string; role: string }
export type ApiValues = Record<string, unknown>;

export interface ApiChart { type: string; x?: string | null; y?: string[] | null }
export interface ApiFilter { field: string; operator: string; value?: string | null; valueTo?: string | null; values?: string[] | null; parameter?: string | null }
export interface ApiMeasure { key?: string | null; function: string; field?: string | null; label?: string | null }
export interface ApiParameter { name: string; label?: string | null; type: string; required: boolean; default?: string | null; options?: string[] | null }

/** A report's (or template's) design */
export interface ApiDesign {
  id: string;
  code: string;
  name: string;
  description: string | null;
  source: string;
  columns: { field: string; label?: string | null }[];
  filters: ApiFilter[];
  parameters: ApiParameter[];
  groupBy: string[];
  measures: ApiMeasure[];
  sort: { field: string; descending: boolean }[];
  rowLimit?: number | null;
  chart: ApiChart | null;
  visibility: string;
  revision: number;
}

export interface ApiResult { columns: ApiColumn[]; rows: ApiValues[]; hasMore: boolean; total: number | null; chart: ApiChart | null; generatedAt: string }

export interface ApiKpiValue {
  code: string;
  name: string;
  module: string | null;
  value: number | null;
  display: string;
  target: number | null;
  targetDisplay: string | null;
  status: string;
  trendPercent: number | null;
  trendDays: number;
  error: string | null;
}

export interface ApiWidgetData {
  key: string;
  title: string | null;
  type: string;
  reportName: string | null;
  columns: ApiColumn[] | null;
  rows: ApiValues[] | null;
  value: unknown;
  valueLabel: string | null;
  chart: ApiChart | null;
  hasMore: boolean;
  error: string | null;
  kpis: ApiKpiValue[] | null;
}

export interface ApiSchedule {
  id: string;
  code: string;
  name: string;
  reportCode: string;
  reportName: string;
  schedule: string;
  format: string;
  recipientCount: number;
  status: string;
  nextRunAt: string | null;
  lastStatus: string | null;
  lastError: string | null;
}

export interface ApiPeople { users: { key: string; name: string; email: string | null; role: string | null }[]; roles: string[] }

export interface ApiSettings {
  settings: {
    defaultFormat: string | null;
    retentionDays: number;
    rateLimitPerHour: number;
    ipAllowlist: string[];
    watermark: boolean;
    refreshSeconds: number;
    cacheSeconds: number;
    refreshOnOpen: boolean;
  };
  canEdit: boolean;
}

/* ===== Texts ===== */

export const when = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)) : '—');
export const day = (iso: string | null | undefined): string => (iso ? dateLabel(new Date(iso)) : '—');

const FORMAT_LABELS: Record<string, string> = { pdf: 'PDF', xlsx: 'Excel', csv: 'CSV', docx: 'Word', pptx: 'PowerPoint', json: 'JSON' };
export const formatLabel = (format: string): string => FORMAT_LABELS[format] ?? format.toUpperCase();

/** 1234 → "1.2 KB" */
export const sizeLabel = (bytes: number): string =>
  bytes >= 1_048_576 ? `${num(bytes / 1_048_576, 1)} MB` : bytes >= 1024 ? `${num(bytes / 1024, 1)} KB` : `${num(bytes)} B`;

/** A figure without needless decimals: 12, 12.35 */
export const figure = (value: number): string => num(value, Number.isInteger(value) ? 0 : 2);

/** A result cell as people read it */
export function cellText(value: unknown, type: string): string {
  if (value === null || value === undefined || value === '') return '—';
  if (Array.isArray(value)) return value.map((v) => cellText(v, type)).join(', ') || '—';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (type === 'Date' && typeof value === 'string') return when(value);
  if (typeof value === 'number') return figure(value);
  return String(value);
}

/** The groups of a grouped result with one of its totals, for charts */
export function groupsOf(result: { columns: ApiColumn[] | null; rows: ApiValues[] | null; chart: ApiChart | null }): { column: ApiColumn | null; measure: ApiColumn | null; groups: { raw: string; label: string; value: number }[] } {
  const columns = result.columns ?? [];
  const wantedX = result.chart?.x;
  const wantedY = result.chart?.y?.[0];
  const column = columns.find((c) => c.role === 'group' && c.key === wantedX) ?? columns.find((c) => c.role === 'group') ?? null;
  const measure = columns.find((c) => c.role === 'measure' && c.key === wantedY) ?? columns.find((c) => c.role === 'measure') ?? null;
  const groups = column && measure
    ? (result.rows ?? []).map((r) => {
      const raw = r[column.key];
      return { raw: raw === null || raw === undefined ? '' : String(raw), label: raw === null || raw === undefined || raw === '' ? 'Not set' : cellText(raw, column.type), value: Number(r[measure.key]) || 0 };
    })
    : [];
  return { column, measure, groups };
}

/* ===== Recipients: "User:key", "Role:name", "List:code" ===== */

export function recipientOf(value: string): { type: string; key: string } {
  const at = value.indexOf(':');
  return { type: value.slice(0, at), key: value.slice(at + 1) };
}

/**
 * Reading from and saving to the server for the Reporting Engine pages (api mode). Mock mode doesn't use it: the pages
 * then change their sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class ReportingStore {
  readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();

  readonly people = signal<ApiPeople>({ users: [], roles: [] });
  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  emptyText(key: string, none: string): string {
    return this.reading()[key] ? 'Loading…' : this.errors()[key] ?? none;
  }

  /** A later read of the same `key` replaces this one */
  read<T>(key: string, path: string, ok: (value: T) => void, params: Record<string, string | number | boolean> = {}): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    this.errors.update(({ [key]: _, ...rest }) => rest);
    const last = () => this.reading()[key] === mine;
    const done = () => this.reading.update((r) => ({ ...r, [key]: 0 }));
    this.http.get<T>(`${REP_API}/${path}`, { params }).subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(); this.errors.update((all) => ({ ...all, [key]: platformError(e) })); this.toast.show(platformError(e)); } }
    });
  }

  /** One change at a time. `ok` when it was saved; `again` (reading what it touches) also after a refusal. */
  save<T>(call: Observable<T>, ok: (value: T) => void, again?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); again?.(); return; }
    this.saving.set(true);
    call.subscribe({
      next: (value) => { this.saving.set(false); ok(value); again?.(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); again?.(); }
    });
  }

  post<T>(path: string, body: unknown = {}): Observable<T> { return this.http.post<T>(`${REP_API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${REP_API}/${path}`, body); }
  remove(path: string): Observable<unknown> { return this.http.delete(`${REP_API}/${path}`); }

  readPeople(): void { this.read<ApiPeople>('people', 'people', (p) => this.people.set(p)); }

  /** Saves a file of the server on the user's computer; with `body` the file is made by a POST */
  file(path: string, name: string, body: unknown, ok?: () => void): void {
    if (this.saving()) { this.toast.show('Still working on the last file – try again in a moment'); return; }
    this.saving.set(true);
    const url = `${REP_API}/${path}`;
    const call = body === undefined ? this.http.get(url, { responseType: 'blob' }) : this.http.post(url, body, { responseType: 'blob' });
    call.subscribe({
      next: (blob) => {
        this.saving.set(false);
        const link = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = link;
        a.download = name;
        a.click();
        URL.revokeObjectURL(link);
        this.toast.show(`${name} downloaded`);
        ok?.();
      },
      error: (e: { error?: unknown }) => {
        this.saving.set(false);
        if (!(e.error instanceof Blob)) { this.toast.show(platformError(e)); return; }
        void e.error.text().then((text) => {
          let message = '';
          try { message = JSON.parse(text).message ?? ''; } catch { /* not a JSON answer */ }
          this.toast.show(message || platformError(e));
        });
      }
    });
  }
}
