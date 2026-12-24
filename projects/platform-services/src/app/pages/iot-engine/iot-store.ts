import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { DateScopeService, isMockMode } from 'shared-ui';
import { Toast, dateTimeLabel, num } from '../../kit';
import { platformApi, platformError } from '../../shared/platform-api';

export const IOT_API = platformApi('iot-engine');

/* ===== What the server answers ===== */

export interface ApiPage<T> { items: T[]; total: number; page: number; pages: number }
export interface ApiSite { id: string; code: string | null; name: string }

/** One integration ("connection") with its devices and last 24 hours */
export interface ApiIntegration {
  id: string;
  code: string;
  name: string;
  description: string | null;
  protocol: string;
  status: string;
  autoRegister: boolean;
  siteId: string | null;
  siteName: string | null;
  deviceType: string | null;
  manufacturer: string | null;
  syncMode: string | null;
  plannedDevices: number | null;
  devices: number;
  online: number;
  offline: number;
  pending: number;
  devicesWithIssues: number;
  rejected24h: number;
  /** Healthy, Degraded, Down, Inactive or No traffic */
  health: string;
  lastMessageAt: string | null;
}

export interface ApiIntegrationSummary {
  totalIntegrations: number;
  connectedDevices: number;
  offlineDevices: number;
  devicesWithIssues: number;
  dataIngestion24hDisplay: string;
  integrationHealthPercent: number | null;
}

export interface ApiKey { connection: { id: string; name: string }; key: string; header: string; ingestPath: string }
export interface ApiCheck { name: string; level: string; message: string }
export interface ApiTest { level: string; message: string; checks: ApiCheck[] }

export interface ApiDevice {
  id: string;
  deviceId: string;
  name: string;
  integration: string | null;
  siteName: string | null;
  firmwareVersion: string | null;
  lastSeenAt: string | null;
  status: string;
  connectivity: string;
}

export interface ApiMapping { id?: string; sourceField: string; platformField: string; transform: string; options?: unknown }
export interface ApiLog { id: string; at: string; connectionId: string | null; connectionCode: string | null; level: string; message: string; detail: string | null }

export interface ApiOverview {
  processed24h: number;
  ingestPerSecond: number;
  processedPerSecond: number;
  receivedChangePercent: number | null;
  processedChangePercent: number | null;
  latencyMs: number | null;
  latencyChangePercent: number | null;
  health: string;
  reasons: string[];
  stages: { key: string; perSecond: number; latencyMs: number | null }[];
  series: { at: string; received: number; processed: number }[];
}

export interface ApiWindow { metric: string; name: string; unit: string | null; window: string; average: number; highest: number; devices: number }

export interface ApiProcessing {
  transformations: { key: string; name: string; detail: string; enabled: boolean; required: boolean }[];
  outputs: { key: string; icon: string; name: string; detail: string; active: boolean; available: boolean }[];
  tiers: { key: string; tier: string; store: string; days: number; records: number; bytes: number; options: number[] }[];
  settings: { batchSize: number; maxLatencyMs: number; dedupeSeconds: number; dropInvalid: boolean; backpressure: boolean };
  limits: { maxBatchSize: number; dedupeOptions: number[] };
}

/** One rule, as both Data Processing and Event Management list it */
export interface ApiRule {
  id: string;
  code: string;
  name: string;
  condition: string;
  action: string;
  eventType: string | null;
  severity: string;
  correlation: string | null;
  enabled: boolean;
  hits24h: number;
  assignTo: string | null;
  notify: string[];
  canChange: boolean;
}

export interface ApiCondition { error: string | null; warning: string | null }

export interface ApiFollowUp { action: string; status: string; reference: string | null; note: string | null; assignTo: string | null }

export interface ApiEvent {
  id: string;
  number: string;
  eventType: string | null;
  kind: string;
  title: string;
  deviceNumber: string | null;
  deviceKey: string | null;
  deviceName: string | null;
  assetCode: string | null;
  location: string | null;
  siteName: string | null;
  severity: string;
  status: string;
  raisedAt: string;
  occurrences: number;
  condition: string | null;
  lastValue: string | null;
  ruleName: string | null;
  followUp: ApiFollowUp | null;
  relatedDevices: string[] | null;
  escalationLevel: number;
  acknowledgedBy: string | null;
  resolvedBy: string | null;
  resolution: string | null;
  canAct: boolean;
}

export interface ApiEventGroup { key?: string | null; name: string; total: number; open: number; critical: number }

export interface ApiEventOverview {
  total: number;
  open: number;
  escalated: number;
  acknowledged: number;
  inProgress: number;
  resolved24h: number;
  responseMinutes: number | null;
  responseChangePercent: number | null;
  live: number;
  archived: number;
  byType: ApiEventGroup[];
  bySite: ApiEventGroup[];
}

export interface ApiTrendDay { day: string; critical: number; high: number; medium: number; low: number }

interface ApiPerson { key: string; name: string }
export interface ApiEventSettings {
  types: { name: string; severity: string }[];
  channels: { key: string; name: string; enabled: boolean; available: boolean; note: string | null }[];
  recipients: ApiPerson[];
  escalation: { level: number; afterMinutes: number; notify: ApiPerson[] }[];
  liveSeconds: number;
  dedupeMinutes: number;
  autoAcknowledgeLow: boolean;
  autoClose: boolean;
  onlineDays: number;
  archiveDays: number;
}

export interface ApiPeople { users: { key: string; name: string; role: string | null }[]; roles: string[] }

/* ===== Texts ===== */

export const when = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)) : '—');

/** A figure without needless decimals: 12, 0.35 */
export const figure = (value: number): string => num(value, Number.isInteger(value) ? 0 : 2);

/** "+18%", "-3.5%"; nothing without a figure to compare with */
export const change = (percent: number | null | undefined): string | undefined =>
  percent === null || percent === undefined ? undefined : `${percent > 0 ? '+' : ''}${percent}%`;

/** 30 → "30 days", 1095 → "3 years" */
export const daysLabel = (days: number): string => {
  const [n, unit] = days >= 365 && days % 365 === 0 ? [days / 365, 'year'] : [days, 'day'];
  return `${n} ${unit}${n === 1 ? '' : 's'}`;
};

/** 0 → "Off", 30 → "30 sec", 300 → "5 min" */
export const secondsLabel = (seconds: number): string => (!seconds ? 'Off' : seconds % 60 ? `${seconds} sec` : `${seconds / 60} min`);

export const sizeLabel = (bytes: number): string =>
  bytes >= 1_073_741_824 ? `${num(bytes / 1_073_741_824, 1)} GB` : bytes >= 1_048_576 ? `${num(bytes / 1_048_576, 1)} MB` : bytes >= 1024 ? `${num(bytes / 1024, 1)} KB` : `${num(bytes)} B`;

/** "Shift Lead, ann" → its names */
export const names = (text: string): string[] => text.split(/[,;]/).map((n) => n.trim()).filter(Boolean);

/** Choices of a list, with the value in use when it isn't one of them */
export const withCurrent = (choices: number[], current: number): number[] => (choices.includes(current) ? choices : [...choices, current].sort((a, b) => a - b));

/** The header's date range as from / to (to: not included) */
export function rangeParams(scope: DateScopeService): Record<string, string> {
  const range = scope.range();
  const iso = (ms: number) => (Number.isFinite(ms) && Math.abs(ms) < 8.64e15 ? new Date(ms).toISOString() : '');
  if (!range) return {};
  const [from, to] = [iso(range[0]), iso(range[1])];
  return { ...(from ? { from } : {}), ...(to ? { to } : {}) };
}

/**
 * Reading from and saving to the server for the IoT Engine pages (api mode). Mock mode doesn't use it: the pages then
 * change their sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class IotStore {
  readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();

  readonly people = signal<ApiPeople>({ users: [], roles: [] });
  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  emptyText(key: string, none: string): string {
    return this.errors()[key] ?? (this.reading()[key] ? 'Loading…' : none);
  }

  /** A later read of the same `key` replaces this one. `quiet`: a refresh nobody asked for, so a failure isn't announced. */
  read<T>(key: string, path: string, ok: (value: T) => void, params: Record<string, string | number | boolean> = {}, quiet = false): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    const last = () => this.reading()[key] === mine;
    const done = (error?: string) => {
      this.reading.update((r) => ({ ...r, [key]: 0 }));
      this.errors.update(({ [key]: _, ...rest }) => (error ? { ...rest, [key]: error } : rest));
    };
    this.http.get<T>(`${IOT_API}/${path}`, { params }).subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(platformError(e)); if (!quiet) this.toast.show(platformError(e)); } }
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

  post<T>(path: string, body: unknown = {}): Observable<T> { return this.http.post<T>(`${IOT_API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${IOT_API}/${path}`, body); }
  remove<T = unknown>(path: string): Observable<T> { return this.http.delete<T>(`${IOT_API}/${path}`); }

  readPeople(): void { this.read<ApiPeople>('people', 'people', (p) => this.people.set(p)); }
}
