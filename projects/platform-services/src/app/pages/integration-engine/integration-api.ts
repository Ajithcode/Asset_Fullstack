import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast, dateTimeLabel, num } from '../../kit';
import { batch, platformApi, platformError } from '../../shared/platform-api';

export const IE_API = platformApi('integration-engine');

/* ===== What the server answers ===== */

export interface ApiPage<T> { items: T[]; total: number; page: number; pageSize: number }

/** A sync job: a row of Data Sync, and an integration flow */
export interface ApiJobRow {
  id: string; code: string; name: string; entity: string; recordType: string | null; sourceSystemId: string; sourceSystemCode: string; sourceSystemName: string; sourceVendor: string | null;
  targetModule: string | null; syncType: string; schedule: string; lastRunAt: string | null; lastRunStatus: string; status: string; running: boolean; ready: boolean; missing: string[];
  mappedFields: number; conflictRule: string; retryPolicy: string; dataScope: string; filters: string; nextRunAt: string | null; trigger: string; steps: string[];
}
/** The whole job: saving sends what the form doesn't show as it was */
export interface ApiJob {
  id: string; code: string; name: string; description: string | null; systemId: string; direction: string; entity: string; recordType: string | null; targetModule: string | null;
  endpointCode: string | null; outboundEndpointCode: string | null; conflictRule: string; scheduleTimeZone: string | null;
}
export interface ApiRunRow {
  id: string; number: string; jobId: string; jobCode: string; jobName: string; systemCode: string | null; type: string; direction: string; startTime: string; durationSeconds: number | null;
  records: number; failed: number; conflicts: number; status: string; message: string | null;
}
/** What Run now gives back */
export interface ApiRun { number: string; status: string; direction: string; read: number; sent: number; created: number; updated: number; failed: number; conflicts: number; message: string | null }
export interface ApiSystemSync { runs: number; failed: number; records: number; failedRecords: number; problems: string[]; notRun: string[] }

export interface ApiMapRow { asset360Field: string | null; externalField: string | null; transform: string | null; value: string | null; required: boolean; asset360Label?: string | null }
export interface ApiMapping {
  jobId: string; code: string; name: string; direction: string; dataObject: string; keyField: string | null; rows: ApiMapRow[];
  read: { code: string; method: string; path: string; listAt: string | null } | null; send: { code: string; method: string; path: string } | null;
  dataScope: string; conflictRule: string; watermarkField: string | null; watermarkParam: string | null;
  asset360Fields: { key: string; label: string; key360: boolean }[]; ready: boolean; missing: string[];
}
export interface ApiMappingRow extends ApiMapRow { jobId: string; jobName: string; systemId: string; systemName: string; direction: string; isKey: boolean }

export interface ApiFormOptions {
  sourceSystems: { id: string; code: string; name: string; vendor: string | null }[]; targetModules: string[]; syncTypes: string[]; schedules: string[];
  dataObjects: { name: string; module: string; recordType: string }[]; conflictRules: { value: string; label: string }[]; dataScopes: string[]; retryPolicies: string[];
}
export const NO_OPTIONS: ApiFormOptions = {
  sourceSystems: [], targetModules: [], syncTypes: [], schedules: [], dataObjects: [], conflictRules: [], dataScopes: [], retryPolicies: []
};

/** An outside system, as saved (the secret itself never comes back) */
export interface ApiSystem {
  id: string; code: string; name: string; description: string | null; category: string; vendor: string | null; environment: string; baseUrl: string | null; authType: string;
  authUserName: string | null; apiKeyHeader: string | null; tokenUrl: string | null; tokenScope: string | null; hasSecret: boolean; secretHint: string | null; headers: Record<string, string>;
  timeoutSeconds: number | null; healthPath: string | null; contactName: string | null; contactEmail: string | null; status: string; systemType: string | null; integrationType: string | null;
  direction: string | null; dataExchanged: string | null; connectorVersion: string | null;
}
export interface ApiConnector {
  id: string; code: string; name: string; system: string; protocol: string | null; version: string | null; environment: string; status: string; enabled: boolean; health: string;
  healthReason: string | null; lastCheckAt: string | null; latencyMs: number | null; calls24Hours: number; successRate: number | null; baseUrl: string | null; authType: string;
  hasSecret: boolean; secretHint: string | null;
}
export interface ApiChannel {
  id: string; name: string; kind: string; waiting: number; failed: number; held: number; ratePerMinute: number; consumers: number; consumer: string; published: number;
  oldestWaitingAt: string | null; lastError: string | null; canPublish: boolean; note: string | null;
}
export interface ApiLogs { items: { id: string; time: string; level: string; source: string; message: string; ms: number | null; reference: string | null }[]; total: number; page: number; pageSize: number; info: number; warn: number; error: number }
export interface ApiEngineSettings {
  environment: string; timeoutSec: number; retries: number; backoff: string; rateLimit: number; alertEmail: string | null; auditLogging: boolean; payloadLogging: boolean; deadLetter: boolean;
  savedAt: string | null; savedBy: string | null;
}

/* ===== Texts ===== */

export const when = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)) : '–');
export const percent = (value: number | null | undefined): string => (value === null || value === undefined ? '–' : `${num(value, value % 1 ? 2 : 0)}%`);
export const plural = (n: number, one: string, many = one + 's'): string => `${num(n)} ${n === 1 ? one : many}`;

/** 12800000 → "12.8M" */
export function compact(n: number): string {
  const step = n >= 1e9 ? [1e9, 'B'] as const : n >= 1e6 ? [1e6, 'M'] as const : n >= 1e4 ? [1e3, 'K'] as const : null;
  return step ? `${num(n / step[0], 1)}${step[1]}` : num(n);
}

/** Transformations: the server's name and the screen's, with what its value box is for */
export const TRANSFORMS: { key: string; label: string; hint?: string }[] = [
  { key: 'None', label: 'Direct' },
  { key: 'ValueMap', label: 'Value Map', hint: 'In Service=ACTIVE; Retired=INACTIVE' },
  { key: 'CodeMap', label: 'Code Map', hint: 'PLANT-1=1000; PLANT-2=2000' },
  { key: 'Formula', label: 'Formula', hint: '{firstName} {lastName} or ={qty} * {price}' },
  { key: 'Lookup', label: 'Lookup', hint: 'Job code and field, e.g. VENDORS.name' },
  { key: 'Trim', label: 'Trim Spaces' }, { key: 'Upper', label: 'Upper Case' }, { key: 'Lower', label: 'Lower Case' }, { key: 'Number', label: 'Number' }, { key: 'Integer', label: 'Whole Number' },
  { key: 'Boolean', label: 'Yes / No' }, { key: 'Date', label: 'Date', hint: 'Format, e.g. yyyy-MM-dd (optional)' }, { key: 'Text', label: 'Text' },
  { key: 'Constant', label: 'Fixed Value', hint: 'The value to send' }, { key: 'Default', label: 'Default When Empty', hint: 'The value when it is empty' }
];
export const transformLabel = (key: string | null): string => TRANSFORMS.find((t) => t.key === (key ?? 'None'))?.label ?? key ?? 'Direct';
export const transformHint = (key: string | null): string => TRANSFORMS.find((t) => t.key === key)?.hint ?? '';

/** Logo of a system: SAP, Oracle, Dynamics, or its short name */
export function logoOf(vendor: string | null, short: string): string {
  const v = (vendor ?? '').toLowerCase();
  return v.includes('sap') ? 'SAP' : v.includes('oracle') ? 'Oracle' : v.includes('dynamics') ? 'Dynamics' : v.includes('microsoft') ? 'Microsoft' : short;
}

/** Tone of a sync run or job */
export const runTone = (status: string): string => ({ Success: 'green', Partial: 'amber', Failed: 'red', Running: 'blue' })[status] ?? 'grey';

/** "Employee Sync: 120 records, 2 failed" */
export function runText(name: string, r: ApiRun): string {
  if (r.status === 'Failed') return `${name} failed${r.message ? `: ${r.message}` : ''}`;
  const moved = r.direction === 'Outbound' ? r.sent : r.read + r.sent;
  return `${name}: ${plural(moved, 'record')}` + (r.conflicts ? `, ${plural(r.conflicts, 'conflict')}` : '') + (r.failed ? `, ${num(r.failed)} failed` : '');
}

export function syncText(name: string, r: ApiSystemSync): string {
  return `${name}: ${plural(r.runs, 'job')} run, ${plural(r.records, 'record')}` + (r.failed ? `, ${plural(r.failed, 'job')} failed – ${r.problems[0] ?? 'see the logs'}` : '')
    + (r.notRun.length ? `; ${r.notRun.length} not run – ${r.notRun[0]}` : '');
}

/** The browser's time zone: daily, weekly and monthly times of new jobs are meant in it */
export const timeZone = (): string | null => Intl.DateTimeFormat().resolvedOptions().timeZone || null;

/**
 * Reading from and saving to the server for the Integration Engine pages (api mode). Mock mode doesn't use it: the pages
 * then change their sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class IntegrationApi {
  readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();
  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  emptyText(key: string, none: string): string {
    return this.errors()[key] ?? (this.reading()[key] ? 'Loading…' : none);
  }

  /** A later read of the same `key` replaces this one */
  read<T>(key: string, path: string, ok: (value: T) => void, params: Record<string, string | number | boolean> = {}): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    const last = () => this.reading()[key] === mine;
    const done = (error?: string) => {
      this.reading.update((r) => ({ ...r, [key]: 0 }));
      this.errors.update(({ [key]: _, ...rest }) => (error ? { ...rest, [key]: error } : rest));
    };
    this.http.get<T>(`${IE_API}/${path}`, { params }).subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(platformError(e)); this.toast.show(platformError(e)); } }
    });
  }

  /** One change at a time. `ok` when it was saved; `again` (reading what it touches) also after a refusal. */
  save<T>(call: Observable<T>, ok: (value: T) => void, again?: () => void): void {
    if (this.saving()) { this.toast.show('Still working on the last change – try again in a moment'); again?.(); return; }
    this.saving.set(true);
    call.subscribe({
      next: (value) => { this.saving.set(false); ok(value); again?.(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); again?.(); }
    });
  }

  get<T>(path: string): Observable<T> { return this.http.get<T>(`${IE_API}/${path}`); }
  post<T>(path: string, body: unknown = {}): Observable<T> { return this.http.post<T>(`${IE_API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${IE_API}/${path}`, body); }
  remove<T = unknown>(path: string, params: Record<string, string> = {}): Observable<T> { return this.http.delete<T>(`${IE_API}/${path}`, { params }); }

  /** Runs jobs one after another and says how it went; `again` reads what they changed */
  runAll(jobs: { id: string; name: string }[], again: () => void): void {
    const runs: { name: string; run: ApiRun }[] = [];
    this.save(batch(jobs, (j) => j.name, (j) => this.post<ApiRun>(`sync/jobs/${j.id}/run`).pipe(tap((run) => runs.push({ name: j.name, run })))), (refused) => {
      if (jobs.length === 1) { this.toast.show(refused[0] ?? runText(runs[0].name, runs[0].run)); return; }
      const problems = [...runs.filter((r) => r.run.status === 'Failed').map((r) => runText(r.name, r.run)), ...refused];
      this.toast.show(`${plural(jobs.length - problems.length, 'sync job')} completed` + (problems.length ? `; ${problems.length} did not – ${problems[0]}` : ''));
    }, again);
  }

  /** Downloads a file the server makes */
  file(path: string, name: string, params: Record<string, string | number | boolean> = {}): void {
    if (this.saving()) { this.toast.show('Still working on the last change – try again in a moment'); return; }
    this.saving.set(true);
    this.http.get(`${IE_API}/${path}`, { params, responseType: 'blob' }).subscribe({
      next: (blob) => {
        this.saving.set(false);
        const link = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = link;
        a.download = name;
        a.click();
        URL.revokeObjectURL(link);
        this.toast.show(`${name} downloaded`);
      },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); }
    });
  }
}
