import { Injectable, inject } from '@angular/core';
import { Observable, of } from 'rxjs';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { AuditCategory, AuditEvent, AuditFilters, AuditOutcome, SavedAuditFilter } from './audit-log.model';
import { AUDIT_CATEGORIES, AUDIT_DAY, PREVIOUS_DAY_STATS, seedAuditEvents } from './audit-log.data';
import { toCsv } from './audit-log.util';

// DEMO MODE: audit events are generated in memory (static demo data, audit-log.data.ts); the log is read-only and append-only.
// The service keeps the EventLog audit API's shape: paged, filtered queries with per-tab counts, filters, export and detail.

export function emptyFilters(): AuditFilters {
  return { from: AUDIT_DAY, to: AUDIT_DAY, eventType: '', module: '', user: '', severity: '', ip: '', outcome: '' };
}

export type AuditSortKey = 'timestamp' | 'event' | 'user' | 'ip' | 'severity';

export interface AuditQuery {
  filters: AuditFilters;
  category: '' | AuditCategory;
  sortKey: AuditSortKey;
  sortDir: 1 | -1;
  page: number;
  pageSize: number;
}

export interface AuditPage {
  items: AuditEvent[];
  total: number;
  /** All Events count under the filters (every tab together). */
  allCount: number;
  categoryCounts: Map<AuditCategory, number>;
}

export interface AuditStats {
  eventsToday: number;
  eventsYesterday: number;
  criticalToday: number;
  criticalYesterday: number;
  configurationToday: number;
  configurationYesterday: number;
  failedToday: number;
  failedYesterday: number;
}

const SEVERITY_RANK: Record<string, number> = { Low: 1, Medium: 2, High: 3, Critical: 4 };

/** Most rows the CSV export returns (as the audit API). */
const EXPORT_LIMIT = 50000;

const CHANGED_PREFIX = 'Changed: ';

/**
 * Edits that record what changed (role fields, permission matrix / module access) store it as
 * "Changed: Status: Active → Inactive; Assets › edit: none → full; … and 3 more". Split into the drawer's
 * before / after boxes, one "field: value" line per change; other details stay as they are.
 */
export function withChanges<T extends Pick<AuditEvent, 'details' | 'before' | 'after'>>(event: T): T {
  const details = event.details ?? '';
  if (!details.startsWith(CHANGED_PREFIX)) return event;
  const before: string[] = [];
  const after: string[] = [];
  let count = 0;
  for (const entry of details.slice(CHANGED_PREFIX.length).split('; ')) {
    const arrow = entry.lastIndexOf(' → ');
    const colon = arrow < 0 ? -1 : entry.indexOf(': ');
    if (arrow < 0 || colon < 0 || colon > arrow) {
      // "… and N more"
      before.push(entry);
      after.push(entry);
      continue;
    }
    const field = entry.slice(0, colon);
    before.push(`${field}: ${entry.slice(colon + 2, arrow)}`);
    after.push(`${field}: ${entry.slice(arrow + 3)}`);
    count++;
  }
  return {
    ...event,
    before: before.join('\n'),
    after: after.join('\n'),
    details: `${count} change${count === 1 ? '' : 's'}, shown under Value Change (— = not set).`
  };
}

export function auditErrorMessage(err: unknown): string {
  return err instanceof Error && err.message ? err.message : 'The audit log could not be loaded.';
}

@Injectable({ providedIn: 'root' })
export class AuditLogService {
  /** Date range chosen in the header (by event time); intersects the page's own From / To */
  private readonly dateScope = inject(DateScopeService);
  /** Site chosen in the header (by the event's location) */
  private readonly siteScope = inject(SiteScopeService);
  /** Frozen: logs are immutable, nothing in the UI can change them. */
  private readonly events: readonly AuditEvent[] = Object.freeze(seedAuditEvents().map((e) => Object.freeze(withChanges(e))));
  /** Saved filters are kept for this session only. */
  private readonly saved: SavedAuditFilter[] = [];

  readonly categories: AuditCategory[] = [...AUDIT_CATEGORIES];
  eventTypes: string[] = [];
  modules: string[] = [];
  users: string[] = [];
  outcomes: AuditOutcome[] = ['Success', 'Failed'];

  /** Dropdown values (event types, modules, users, outcomes) taken from the stored events. */
  loadFilterOptions(): Observable<void> {
    const distinct = (values: string[]) => [...new Set(values.filter(Boolean))].sort((a, b) => a.localeCompare(b));
    this.eventTypes = distinct(this.events.map((e) => e.event));
    this.modules = distinct(this.events.map((e) => e.module));
    this.users = distinct(this.events.map((e) => e.user));
    const order: AuditOutcome[] = ['Success', 'Failed', 'Blocked'];
    this.outcomes = order.filter((o) => this.events.some((e) => e.outcome === o));
    return of(undefined);
  }

  /** Everything except the category chip. */
  private filter(f: AuditFilters): AuditEvent[] {
    const ip = f.ip.trim();
    return this.events.filter((e) => {
      const day = e.timestamp.slice(0, 10);
      return (
        (!f.from || day >= f.from) &&
        (!f.to || day <= f.to) &&
        this.dateScope.matches(e.timestamp) &&
        (this.siteScope.isAll() || !e.location || this.siteScope.matches(e.location)) &&
        (!f.eventType || e.event === f.eventType) &&
        (!f.module || e.module === f.module) &&
        (!f.user || e.user === f.user) &&
        (!f.severity || e.severity === f.severity) &&
        (!f.outcome || e.outcome === f.outcome) &&
        (!ip || e.ip.startsWith(ip))
      );
    });
  }

  private sorted(rows: AuditEvent[], key: AuditSortKey, dir: 1 | -1): AuditEvent[] {
    const value = (e: AuditEvent): string | number => (key === 'severity' ? SEVERITY_RANK[e.severity] ?? 0 : key === 'ip' ? e.ip : e[key]);
    return [...rows].sort((a, b) => {
      const x = value(a);
      const y = value(b);
      const c = typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y));
      return (c || a.timestamp.localeCompare(b.timestamp)) * dir;
    });
  }

  /** One page of the current tab, plus every tab's count under the same filters. */
  query(q: AuditQuery): Observable<AuditPage> {
    const base = this.filter(q.filters);
    const counts = new Map<AuditCategory, number>();
    for (const e of base) counts.set(e.category, (counts.get(e.category) ?? 0) + 1);
    const tab = q.category ? base.filter((e) => e.category === q.category) : base;
    const start = (Math.max(1, q.page) - 1) * q.pageSize;
    const items = this.sorted(tab, q.sortKey, q.sortDir).slice(start, start + q.pageSize);
    return of({ items, total: tab.length, allCount: base.length, categoryCounts: counts });
  }

  /** The event as the drawer shows it (actor details are already on the stored record). */
  detail(event: AuditEvent): Observable<AuditEvent> {
    return of(withChanges(this.events.find((e) => e.id === event.id) ?? event));
  }

  /** The filtered events of the current tab as CSV (up to 50,000 rows). */
  exportCsv(filters: AuditFilters, category: '' | AuditCategory): Observable<Blob> {
    const rows = this.sorted(
      this.filter(filters).filter((e) => !category || e.category === category),
      'timestamp',
      -1
    ).slice(0, EXPORT_LIMIT);
    const csv = toCsv(
      ['Event ID', 'Timestamp', 'Event', 'Category', 'Module', 'Action', 'User', 'Role', 'Entity Type', 'Record', 'IP Address', 'Severity', 'Outcome', 'Details'],
      rows.map((e) => [e.id, e.timestamp, e.event, e.category, e.module, e.action, e.user, e.role, e.entityType, e.entity, e.ip, e.severity, e.outcome, e.details ?? ''])
    );
    return of(new Blob(['﻿' + csv], { type: 'text/csv;charset=utf-8' }));
  }

  /** Header stats: today against the previous day (events, critical, configuration changes, failed actions). */
  stats(): Observable<AuditStats> {
    const today = this.events.filter((e) => e.timestamp.startsWith(AUDIT_DAY));
    return of({
      eventsToday: today.length,
      eventsYesterday: PREVIOUS_DAY_STATS.events,
      criticalToday: today.filter((e) => e.severity === 'Critical').length,
      criticalYesterday: PREVIOUS_DAY_STATS.critical,
      configurationToday: today.filter((e) => e.category === 'Configuration').length,
      configurationYesterday: PREVIOUS_DAY_STATS.configuration,
      failedToday: today.filter((e) => e.outcome === 'Failed').length,
      failedYesterday: PREVIOUS_DAY_STATS.failed
    });
  }

  savedFilters(): readonly SavedAuditFilter[] {
    return this.saved;
  }

  saveFilter(filter: SavedAuditFilter): void {
    const i = this.saved.findIndex((s) => s.name.toLowerCase() === filter.name.toLowerCase());
    if (i >= 0) this.saved[i] = filter;
    else this.saved.push(filter);
  }
}
