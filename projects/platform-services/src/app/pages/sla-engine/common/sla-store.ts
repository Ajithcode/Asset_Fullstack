import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, concatMap, finalize, forkJoin, map, of, tap } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { dateLabel } from '../../../kit/format';
import { Toast } from '../../../kit/toast';
import { batch, platformApi, platformError } from '../../../shared/platform-api';
import type { BreachAlert } from '../breach-alerts/breach-alerts.data';
import type { LiveRecord } from '../monitoring/monitoring.data';
import {
  ApiBreach, ApiBreachDetail, ApiOverview, ApiPolicy, ApiPolicyOptions, ApiRun, ApiSetup, ApiSetupOptions, ApiTracker, Person, PolicyInput, ReportBody, alertFromApi, apiRanges,
  liveFromApi, noticesFromApi, policyCopy, policyFromApi, policyToApi, rangeDates, repeatRun, runFromApi, targetFromApi, targetToApi, trendLabels
} from './sla-api';
import {
  BUSINESS_SERVICES, DATE_RANGES, DateRange, ESCALATION_CHANNELS, ESCALATION_ROLES, EscalationLevel, Holiday, OWNERS, POLICY_STATUSES, PRIORITIES, PolicyStatus, PriorityTarget, RECORD_TYPES,
  RecordType, SEED_ESCALATION, SEED_HOLIDAYS, SEED_HOURS, SEED_POLICIES, SEED_TARGETS, SlaPolicy, SlaPriority, WorkDay
} from './sla-common.data';

const API = platformApi('sla-engine');
/** The most open records / alerts the lists show (the server's limit) */
export const LIST_LIMIT = 1000;

/** What can be done to a record's SLA clock from Monitoring (POST trackers/{id}/{action}) */
export type TrackerAction = 'pause' | 'resume' | 'meet' | 'complete' | 'cancel';

/** Lists only some pages need */
export type SlaPart = 'live' | 'breaches' | 'runs';

/**
 * SLA configuration and figures shared by the SLA pages, so edits on one tab show up on the others. In api mode (`api`)
 * every change goes to the server and everything is read again; in mock mode the sample data is changed in place.
 */
@Injectable({ providedIn: 'root' })
export class SlaStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);

  readonly api = !isMockMode();
  readonly policies = signal<SlaPolicy[]>(this.api ? [] : SEED_POLICIES.map((p) => ({ ...p, applicableTo: [...p.applicableTo] })));
  readonly targets = signal<PriorityTarget[]>(this.api ? [] : SEED_TARGETS.map((t) => ({ ...t })));
  /** Default targets time records without an SLA only once they are saved */
  readonly targetsSaved = signal(!this.api);
  readonly escalation = signal<EscalationLevel[]>(this.api ? [] : SEED_ESCALATION.map((e) => ({ ...e })));
  readonly hours = signal<WorkDay[]>(this.api ? [] : SEED_HOURS.map((h) => ({ ...h })));
  readonly holidays = signal<Holiday[]>(this.api ? [] : SEED_HOLIDAYS.map((h) => ({ ...h })));
  readonly pauseOutsideHours = signal(!this.api);
  readonly timeZone = signal('');

  // Choices
  readonly services = signal<string[]>(this.api ? [] : BUSINESS_SERVICES);
  readonly priorities = signal<SlaPriority[]>(this.api ? [] : PRIORITIES);
  readonly statuses = signal<PolicyStatus[]>(this.api ? [] : POLICY_STATUSES);
  private readonly types = signal<RecordType[]>(this.api ? [] : RECORD_TYPES);
  /** The usual record types and any other an SLA covers */
  readonly recordTypes = computed(() => [...new Set([...this.types(), ...this.policies().flatMap((p) => p.applicableTo)])]);
  readonly roles = signal<string[]>(this.api ? [] : ESCALATION_ROLES);
  readonly channels = signal<string[]>(this.api ? [] : ESCALATION_CHANNELS);
  readonly people = signal<Person[]>(this.api ? [] : OWNERS.map((name) => ({ key: name, name })));
  readonly complianceTarget = signal(95);

  // Figures and lists (api mode only; in mock mode the pages have their own sample data)
  readonly ranges: DateRange[] = this.api ? apiRanges() : DATE_RANGES;
  readonly range = signal('30d');
  readonly overview = signal<ApiOverview | null>(null);
  readonly live = signal<LiveRecord[]>([]);
  readonly alerts = signal<BreachAlert[]>([]);
  readonly notices = signal<{ title: string; time: string }[]>([]);
  readonly runs = signal<ApiRun[]>([]);
  readonly recentRuns = computed(() => this.runs().map(runFromApi));
  readonly alertDetail = signal<{ id: string; data: ApiBreachDetail } | null>(null);
  readonly detailError = signal('');

  readonly activePolicies = computed(() => this.policies().filter((p) => p.status === 'Active'));
  /** Compliance of each step of the period that has records */
  readonly complianceTrend = computed(() => {
    const points = this.overview()?.trend ?? [];
    const labels = trendLabels(points);
    const kept = points.map((p, i) => ({ label: labels[i]!, value: p.compliancePercent })).filter((p) => p.value !== null);
    return { labels: kept.map((p) => p.label), values: kept.map((p) => p.value!) };
  });

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private parts: SlaPart[] = [];
  private loaded = false;
  private reading = 0;
  private detailId = '';
  private saved = new Map<string, ApiPolicy>();
  private trackers = new Map<string, ApiTracker>();

  /** Text of an empty table: `none` once the server has answered */
  emptyText(none: string): string {
    return this.loading() ? 'Loading…' : this.error() ?? none;
  }

  /** Reads what a page shows; each page calls it when it opens */
  open(parts: SlaPart[], range: string): void {
    if (!this.api || typeof window === 'undefined') return;
    this.parts = parts;
    if (this.range() !== range) this.overview.set(null);
    this.range.set(range);
    this.refresh();
  }

  setRange(range: string, ok?: () => void): void {
    this.range.set(range);
    this.refresh(ok);
  }

  refresh(ok?: () => void): void {
    this.loading.set(true);
    this.error.set(null);
    const mine = this.reading + 1;
    this.read().pipe(finalize(() => { if (mine === this.reading) this.loading.set(false); })).subscribe({
      next: () => ok?.(),
      error: (e) => { if (mine === this.reading) { this.error.set(this.loaded ? null : platformError(e)); this.fail(e); } }
    });
  }

  private read(): Observable<unknown> {
    const mine = ++this.reading;  // a later read replaces this one
    const dates = rangeDates(this.range());
    const part = <T>(name: SlaPart, call: () => Observable<T>): Observable<T | null> => (this.parts.includes(name) ? call() : of(null));
    return forkJoin({
      policies: this.http.get<ApiPolicy[]>(`${API}/definitions`), options: this.http.get<ApiPolicyOptions>(`${API}/definitions/options`),
      setup: this.http.get<ApiSetup>(`${API}/setup`), choices: this.http.get<ApiSetupOptions>(`${API}/setup/options`),
      overview: this.http.get<ApiOverview>(`${API}/trackers/overview`, { params: dates }),
      live: part('live', () => this.http.get<ApiTracker[]>(`${API}/trackers`, { params: { open: true, limit: LIST_LIMIT } })),
      breaches: part('breaches', () => this.http.get<ApiBreach[]>(`${API}/breaches`, { params: { from: dates.from, limit: LIST_LIMIT } })),
      runs: part('runs', () => this.http.get<{ items: ApiRun[] }>(`${API}/reports/runs`, { params: { limit: 100 } }))
    }).pipe(tap((r) => {
      if (mine !== this.reading) return;
      this.loaded = true;
      this.saved = new Map(r.policies.map((p) => [p.id, p]));
      this.policies.set(r.policies.map(policyFromApi));
      this.services.set(r.options.businessServices);
      this.priorities.set(r.options.priorities as SlaPriority[]);
      this.statuses.set(r.options.statuses as PolicyStatus[]);
      this.types.set(r.options.applicableTo as RecordType[]);
      this.useSetup(r.setup);
      this.roles.set(r.choices.roles);
      this.channels.set(r.choices.channels);
      this.people.set(r.choices.people);
      this.complianceTarget.set(r.choices.complianceTargetPercent);
      this.overview.set(r.overview);
      if (r.live) {
        this.trackers = new Map(r.live.map((t) => [t.id, t]));
        this.live.set(r.live.map(liveFromApi));
      }
      if (r.breaches) {
        this.alerts.set(r.breaches.map(alertFromApi));
        this.notices.set(noticesFromApi(r.breaches));
      }
      if (r.runs) this.runs.set(r.runs.items);
    }));
  }

  private useSetup(s: ApiSetup): void {
    this.targets.set(s.targets.map(targetFromApi));
    this.targetsSaved.set(s.targetsSaved);
    this.escalation.set(s.escalation);
    this.hours.set(s.week);
    this.holidays.set(s.holidays);
    this.pauseOutsideHours.set(s.pauseOutsideHours);
    this.timeZone.set(s.timeZone ?? (Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'));
  }

  // ---------- SLA definitions ----------

  /** `id` left out: a new SLA. Gives the saved SLA's id */
  savePolicy(f: PolicyInput, id: string | null, done: (id: string) => void): void {
    if (!this.api) {
      const policy: SlaPolicy = {
        ...f, id: id ?? this.newId(), name: f.name.trim(), description: f.description.trim(), priority: (f.priority || 'Normal') as SlaPriority, status: f.status as PolicyStatus,
        applicableTo: [...f.applicableTo] as RecordType[], updated: dateLabel()
      };
      this.policies.update((list) => (id ? list.map((p) => (p.id === id ? policy : p)) : [policy, ...list]));
      return done(policy.id);
    }
    const body = policyToApi(f, id ? this.saved.get(id) : undefined);
    this.run(id ? this.http.put<ApiPolicy>(`${API}/definitions/${id}`, body) : this.http.post<ApiPolicy>(`${API}/definitions`, body), (p) => done(p.id));
  }

  duplicatePolicy(p: SlaPolicy, name: string, done: (id: string) => void): void {
    if (!this.api) return this.savePolicy({ ...p, name, status: 'Draft' }, null, done);
    const original = this.saved.get(p.id);
    if (original) this.run(this.http.post<ApiPolicy>(`${API}/definitions`, policyCopy(original, name)), (c) => done(c.id));
  }

  setPolicyStatus(ids: string[], status: PolicyStatus, done: (refused: string[]) => void): void {
    if (!this.api) {
      this.policies.update((list) => list.map((p) => (ids.includes(p.id) ? { ...p, status, updated: dateLabel() } : p)));
      return done([]);
    }
    const action = { Active: 'Activate', Expired: 'Expire', Inactive: 'Deactivate', Draft: 'Draft' }[status];
    this.run(this.bulk(ids, action), done);
  }

  deletePolicies(ids: string[], done: (refused: string[]) => void): void {
    if (!this.api) {
      this.policies.update((list) => list.filter((p) => !ids.includes(p.id)));
      return done([]);
    }
    this.run(this.bulk(ids, 'Delete'), done);
  }

  private bulk(ids: string[], action: string): Observable<string[]> {
    return this.http.post<{ skipped: { name: string | null; reason: string }[] }>(`${API}/definitions/bulk`, { ids, action })
      .pipe(map((r) => r.skipped.map((s) => (s.name ? `${s.name}: ${s.reason}` : s.reason))));
  }

  saveApplicability(changes: Record<string, RecordType[]>, done: () => void): void {
    if (!this.api) {
      this.policies.update((list) => list.map((p) => ({ ...p, applicableTo: [...(changes[p.id] ?? p.applicableTo)] })));
      return done();
    }
    const items = Object.entries(changes).filter(([id]) => this.saved.has(id)).map(([id, applicableTo]) => ({ id, applicableTo }));
    if (!items.length) return done();
    this.run(this.http.put(`${API}/definitions/applicability`, { items }), done);
  }

  private newId(): string {
    const last = Math.max(0, ...this.policies().map((p) => Number(p.id.replace(/\D/g, '')) || 0));
    return `SLA-${String(last + 1).padStart(3, '0')}`;
  }

  // ---------- targets, escalation matrix, calendar ----------

  saveTargets(rows: PriorityTarget[], done: () => void): void {
    if (!this.api) { this.targets.set(rows); return done(); }
    this.run(this.http.put(`${API}/setup/targets`, { targets: rows.map(targetToApi) }), done);
  }

  addLevel(l: Omit<EscalationLevel, 'level'>, done: () => void): void {
    if (!this.api) { this.escalation.update((list) => [...list, { ...l, level: list.length + 1 }]); return done(); }
    this.run(this.http.post(`${API}/setup/escalation`, l), done);
  }

  removeLevel(level: number, done: () => void): void {
    if (!this.api) { this.escalation.update((list) => list.filter((l) => l.level !== level).map((l, i) => ({ ...l, level: i + 1 }))); return done(); }
    this.run(this.http.delete(`${API}/setup/escalation/${level}`), done);
  }

  saveCalendar(week: WorkDay[], pauseOutsideHours: boolean, timeZone: string, done: () => void): void {
    if (!this.api) { this.hours.set(week); this.pauseOutsideHours.set(pauseOutsideHours); return done(); }
    this.run(this.http.put(`${API}/setup/calendar`, { week, pauseOutsideHours, timeZone }), done);
  }

  addHoliday(h: Holiday, done: () => void): void {
    if (!this.api) { this.holidays.update((list) => [...list, h].sort((a, b) => a.date.localeCompare(b.date))); return done(); }
    this.run(this.http.post(`${API}/setup/holidays`, h), done);
  }

  removeHoliday(date: string, done: () => void): void {
    if (!this.api) { this.holidays.update((list) => list.filter((h) => h.date !== date)); return done(); }
    this.run(this.http.delete(`${API}/setup/holidays/${date}`), done);
  }

  // ---------- records and alerts (api mode) ----------

  escalateRecords(rows: LiveRecord[], done: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.ref, (r) => this.http.post(`${API}/trackers/${r.id}/escalate`, {})), done);
  }

  /** Gives the record another owner; other people and roles it is assigned to stay */
  reassign(r: LiveRecord, owner: string, done: () => void): void {
    const t = this.trackers.get(r.id);
    const users = [owner, ...(t?.assignedUsers ?? []).filter((u) => u !== r.ownerKey && u !== owner)];
    this.run(this.http.post(`${API}/trackers/${r.id}/reassign`, { users, roles: t?.assignedRoles ?? [] }), done);
  }

  /** Pause / resume the record's clock, mark every running target met, or close it (complete / cancel); `reason` is kept in its history */
  trackerAction(r: LiveRecord, action: TrackerAction, reason: string, done: () => void): void {
    this.run(this.http.post(`${API}/trackers/${r.id}/${action}`, { reason: reason.trim() || null }), done);
  }

  /** Leaves the breach out of compliance figures; the server needs a reason */
  excludeAlert(a: BreachAlert, remarks: string, done: () => void): void {
    this.run(this.http.post(`${API}/breaches/${a.id}/exclude`, { remarks: remarks.trim() }), done);
  }

  /** Counts an excluded breach again */
  reinstateAlert(a: BreachAlert, remarks: string, done: () => void): void {
    this.run(this.http.post(`${API}/breaches/${a.id}/reinstate`, { remarks: remarks.trim() || null }), done);
  }

  updateAlerts(list: BreachAlert[], change: { status?: string; remarks?: string; description?: string }, done: (refused: string[]) => void): void {
    this.run(batch(list, (a) => a.no, (a) => this.http.put(`${API}/breaches/${a.id}`, change)), done);
  }

  escalateAlert(id: string, done: (level: { level: number; notify: string }) => void): void {
    this.run(this.http.post<{ level: number; notify: string }>(`${API}/breaches/${id}/escalate`, {}), done);
  }

  /** Timeline and related records of the selected alert */
  loadAlert(id: string): void {
    this.detailId = id;
    this.detailError.set('');
    this.http.get<ApiBreachDetail>(`${API}/breaches/${id}`).subscribe({
      next: (data) => { if (this.detailId === id) this.alertDetail.set({ id, data }); },
      error: (e) => { if (this.detailId === id) this.detailError.set(platformError(e)); }
    });
  }

  // ---------- reports (api mode) ----------

  generate(body: ReportBody, done: (run: ApiRun) => void): void {
    this.run(this.http.post<ApiRun>(`${API}/reports/generate`, body), (run) => { done(run); this.download(run.id); });
  }

  regenerate(id: string, done: (run: ApiRun) => void): void {
    const run = this.runs().find((r) => r.id === id);
    if (run) this.generate(repeatRun(run), done);
  }

  removeRun(id: string, done: () => void): void {
    this.run(this.http.delete(`${API}/reports/runs/${id}`), done);
  }

  download(id: string, ok?: () => void): void {
    const name = this.runs().find((r) => r.id === id)?.fileName ?? 'sla-report';
    this.http.get(`${API}/reports/runs/${id}/download`, { responseType: 'blob' }).subscribe({
      next: (file) => {
        const url = URL.createObjectURL(file);
        const a = document.createElement('a');
        a.href = url;
        a.download = name;
        a.click();
        URL.revokeObjectURL(url);
        ok?.();
      },
      error: this.fail
    });
  }

  // ---------- helpers ----------

  private readonly fail = (e: unknown): void => this.toast.show(platformError(e));

  /** One change at a time; then everything is read again (also after a refusal), then `ok` */
  private run<T>(call: Observable<T>, ok: (value: T) => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    call.pipe(
      map((value) => ({ value })),
      catchError((e) => { this.fail(e); return of(null); }),
      concatMap((r) => this.read().pipe(catchError((e) => { this.fail(e); return of(null); }), map(() => r))),
      finalize(() => { this.saving.set(false); this.loading.set(false); })
    ).subscribe((r) => { if (r) ok(r.value); });
  }
}
