import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowLeftRight, ArrowRight, Box, Building2, CalendarDays, ChartNoAxesColumnIncreasing, ChevronLeft, ChevronRight, CircleCheck, Clock, Database,
  EllipsisVertical, Layers, Leaf, LucideAngularModule, LucideIconData, MapPin, Package, Pencil, Play, Plus, RefreshCw, Search, Settings, ShieldCheck,
  TriangleAlert, User, Wrench, X, ArrowLeft, Workflow
} from 'lucide-angular';
import { CartesianChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateLabel, downloadCsv, num } from '../../../kit';
import { rangeParams } from '../../iot-engine/iot-store';
import { IeJobSetup } from '../ie-job-setup';
import { InboundKeys } from './inbound-keys';
import { ApiFormOptions, ApiJob, ApiJobRow, ApiPage, ApiRunRow, IntegrationApi, NO_OPTIONS, compact, logoOf, percent, timeZone, when } from '../integration-api';
import { IeLogo, IeSectionKey, IeTabs, hms, ieCrumbs, randomInt } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  COMPLETED_24H, CONFLICT_RULES, DIRECTIONS, FAILED_24H, FLOW_STEPS, ICON_CHOICES, JobIcon, MONITOR_LABELS, MONITOR_RECORDS, MONITOR_SUCCESS,
  RETRY_POLICIES, SCHEDULES, SOURCE_SYSTEMS, SUCCESS_RATE, SUMMARY, SYNCED_24H, SYNC_JOBS, SYNC_RUNS, SyncDirection, SyncJob, SyncResult, SyncRun, TARGET_MODULES
} from './data-sync.data';

interface JobForm {
  name: string; icon: JobIcon; source: string; target: string; direction: SyncDirection; schedule: string;
  conflictRule: string; dataScope: string; fields: number; filters: string; retryPolicy: string; enabled: boolean;
  /** Api mode: what is synced, and how changed records are found */
  entity: string; changeField: string; changeParam: string;
}

/** Conflicts kept for a person to decide */
interface Conflict { id: string; jobId: string; jobName: string; systemCode: string; key: string; since: string; differences: { field: string; asset360: string | null; source: string | null }[] }
interface Summary { totalSyncJobs: number; activeJobs: number; runningNow: number; conflictsToReview: number; setupNeeded: number; completed24Hours: number; failed24Hours: number; records24Hours: number; successRate24Hours: number | null }
interface Monitoring {
  records: number; successful: number; failed: number; successfulPercent: number | null; failedPercent: number | null; retries: number; averageSeconds: number | null;
  points: { day: string; runs: number; records: number; successRate: number | null }[];
}

const EMPTY_FORM: JobForm = {
  name: '', icon: 'asset', source: 'SAP', target: 'Asset360', direction: 'Inbound', schedule: 'Hourly', conflictRule: CONFLICT_RULES[0],
  dataScope: 'All Records', fields: 10, filters: 'None', retryPolicy: RETRY_POLICIES[0], enabled: true, entity: '', changeField: '', changeParam: ''
};
const PAGE_SIZE = 5;
const JOB_ICONS: Record<JobIcon, LucideIconData> = {
  people: User, asset: Box, location: Building2, workorder: Wrench, attendance: CalendarDays, finance: Database, inventory: Package, environment: Leaf, security: ShieldCheck
};

/** Icon of what a job syncs */
function iconFor(row: ApiJobRow): JobIcon {
  const what = `${row.entity} ${row.recordType ?? ''}`.toLowerCase();
  const icons: [RegExp, JobIcon][] = [
    [/attendance|shift/, 'attendance'], [/employee|contractor|people|person|department|visitor/, 'people'], [/work order/, 'workorder'], [/inventory|item|stock|spare/, 'inventory'],
    [/site|location/, 'location'], [/cost|vendor|purchase|account|invoice/, 'finance'], [/security|alarm|access/, 'security'], [/energy|waste|meter|emission|water/, 'environment']
  ];
  return icons.find(([words]) => words.test(what))?.[1] ?? 'asset';
}

const jobOf = (row: ApiJobRow): SyncJob => ({
  id: row.id, name: row.name, icon: iconFor(row), source: row.sourceSystemId, target: row.targetModule ?? '–', direction: row.syncType as SyncDirection, schedule: row.schedule,
  lastRun: when(row.lastRunAt), result: row.running ? 'Running' : (row.lastRunStatus as SyncResult), enabled: row.status !== 'Disabled', conflictRule: row.conflictRule, dataScope: row.dataScope,
  fields: row.mappedFields, filters: row.filters || 'None', retryPolicy: row.retryPolicy, row
});

@Component({
  selector: 'sps-integration-data-sync',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, IeTabs, IeSection, IeLogo, IeJobSetup, InboundKeys],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './data-sync.css'],
  templateUrl: './data-sync.html',
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class DataSyncPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);
  protected readonly live = inject(IntegrationApi);
  protected readonly api = this.live.api;
  /** Date range chosen in the header (sync runs, by run time) */
  private readonly dateScope = inject(DateScopeService);
  private readonly timers: ReturnType<typeof setTimeout>[] = [];

  protected readonly crumbs = ieCrumbs('Data Sync');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    RefreshCw, Plus, Search, EllipsisVertical, ChevronLeft, ChevronRight, CircleCheck, Settings, Pencil, Database, Box, ArrowLeftRight, ArrowRight, ArrowLeft,
    CalendarDays, ChartNoAxesColumnIncreasing, Layers, TriangleAlert, Clock, Play, X, Workflow, MapPin
  };
  protected readonly num = num;
  protected readonly hms = hms;
  protected readonly stamp = when;
  /** What the form and the filters list; from the server in api mode */
  protected readonly options = signal<ApiFormOptions>(this.api ? NO_OPTIONS : {
    sourceSystems: Object.entries(SOURCE_SYSTEMS).map(([id, name]) => ({ id, code: id, name, vendor: null })), targetModules: Object.keys(TARGET_MODULES), schedules: SCHEDULES, syncTypes: DIRECTIONS,
    conflictRules: CONFLICT_RULES.map((label) => ({ value: label, label })), retryPolicies: RETRY_POLICIES, dataObjects: [], dataScopes: []
  });
  protected readonly targets = computed(() => this.options().targetModules);
  protected readonly directions = DIRECTIONS;
  protected readonly iconChoices = ICON_CHOICES;
  protected readonly flowSteps = FLOW_STEPS;
  private readonly monitoring = signal<Monitoring | null>(null);
  protected readonly summary = computed<{ label: string; value: string; sub: string; tone: string }[]>(() => {
    if (!this.api) return [...SUMMARY];
    const m = this.monitoring();
    const share = (n: number | null | undefined) => (n === null || n === undefined ? '' : `(${percent(n)})`);
    const seconds = m?.averageSeconds ?? null;
    return [
      { label: 'Records Synced', value: compact(m?.records ?? 0), sub: '', tone: 'purple' }, { label: 'Successful', value: compact(m?.successful ?? 0), sub: share(m?.successfulPercent), tone: 'green' },
      { label: 'Failed', value: compact(m?.failed ?? 0), sub: share(m?.failedPercent), tone: 'red' }, { label: 'Retries', value: num(m?.retries ?? 0), sub: '', tone: 'blue' },
      { label: 'Avg. Sync Time', value: seconds === null ? '–' : seconds >= 60 ? `${num(seconds / 60, 1)} min` : `${num(seconds, seconds % 1 ? 1 : 0)} sec`, sub: '', tone: 'blue' }
    ];
  });
  protected readonly monitorLabels = computed(() => (this.api ? (this.monitoring()?.points ?? []).map((p) => dateLabel(new Date(p.day)).replace(/ \d{4}$/, '')) : MONITOR_LABELS));
  protected readonly monitorSeries = computed(() => [
    { name: 'Records Synced', values: this.api ? (this.monitoring()?.points ?? []).map((p) => p.records) : MONITOR_RECORDS, color: RA_COLORS.violet, type: 'bar' as const },
    { name: 'Success Rate', values: this.api ? (this.monitoring()?.points ?? []).map((p) => p.successRate ?? 0) : MONITOR_SUCCESS, color: RA_COLORS.purple, type: 'line' as const, axis: 'right' as const }
  ]);
  /** The chart draws a day without runs at 0% */
  protected readonly idleDays = computed(() => this.api && (this.monitoring()?.points ?? []).some((p) => !p.runs));
  protected readonly rateFrom = computed(() => (this.monitorSeries()[1].values.some((v) => v < 95) ? 0 : 95));
  protected readonly pctFormat = (v: number) => `${num(v, 0)}%`;

  protected readonly jobs = signal<SyncJob[]>(this.api ? [] : SYNC_JOBS.map((j) => ({ ...j })));
  /** Jobs that match the filters on the server; `jobs` holds one page of them */
  private readonly total = signal(0);
  private readonly counts = signal<Summary | null>(null);
  protected readonly conflicts = signal<{ total: number; items: Conflict[] }>({ total: 0, items: [] });
  protected readonly runTotal = computed(() => (this.api ? this.allRuns() : this.scopedRuns().length));
  private readonly allRuns = signal(0);
  /** The job whose mapping and API are open */
  protected readonly setupFor = signal<string | null>(null);
  /** The job a second click deletes */
  protected readonly confirmDelete = signal<string | null>(null);
  private poll?: ReturnType<typeof setTimeout>;
  protected readonly runs = signal<SyncRun[]>(SYNC_RUNS.map((r) => ({ ...r })));
  /** Runs in the header date range (run times carry no year; the demo data is 2026) */
  protected readonly scopedRuns = computed(() => this.api ? this.runs() : this.dateScope.filter(this.runs(), (r) => r.time.replace(/^(\d{1,2} [A-Za-z]{3}),/, '$1 2026,')));
  protected readonly selectedId = signal(this.api ? '' : 'SYN-001');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly query = signal('');
  protected readonly sourceFilter = signal('');
  protected readonly targetFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly showAllRuns = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.timers.forEach(clearTimeout); clearTimeout(this.poll); });
    // Read again when a filter changes, and on coming back from an engine tab
    effect(() => { if (!this.section()) { this.listParams(); this.page(); untracked(() => this.readJobs()); } });
    effect(() => { if (!this.section()) { this.dateScope.range(); untracked(() => this.readRuns()); } });
    effect(() => {
      if (this.section()) return;
      untracked(() => {
        this.live.read<ApiFormOptions>('sync-options', 'sync/form-options', (o) => this.options.set(o));
        this.readFigures();
      });
    });
  }

  private readonly listParams = computed<Record<string, string>>(() => ({
    ...(this.query().trim() ? { search: this.query().trim() } : {}), ...(this.sourceFilter() ? { source: this.sourceFilter() } : {}),
    ...(this.targetFilter() ? { target: this.targetFilter() } : {}), ...(this.statusFilter() ? { status: this.statusFilter() } : {})
  }));

  private readJobs(): void {
    this.live.read<ApiPage<ApiJobRow>>('sync-jobs', 'sync/board', (p) => {
      this.total.set(p.total);
      if (!p.items.length && p.total && this.page() > 1) { this.page.set(this.pageCount()); return; }
      this.jobs.set(p.items.map(jobOf));
      clearTimeout(this.poll);
      if (p.items.some((r) => r.running)) this.poll = setTimeout(() => { if (!this.section()) this.refresh(); }, 10_000);
    }, { ...this.listParams(), page: this.page(), pageSize: PAGE_SIZE });
  }

  private readRuns(): void {
    this.live.read<{ items: ApiRunRow[]; total: number }>('sync-runs', 'sync/runs/list', (r) => {
      this.allRuns.set(r.total);
      this.runs.set(r.items.map((x) => ({ time: when(x.startTime), job: x.jobName, records: x.records, result: x.status as SyncResult, seconds: x.durationSeconds ?? 0, message: x.message })));
    }, { ...rangeParams(this.dateScope), limit: 100 });
  }

  private readFigures(): void {
    this.live.read<Summary>('sync-summary', 'sync/summary', (s) => {
      this.counts.set(s);
      if (s.conflictsToReview) this.live.read<{ total: number; items: Conflict[] }>('sync-conflicts', 'sync/conflicts', (c) => this.conflicts.set(c), { limit: 10 });
      else this.conflicts.set({ total: 0, items: [] });
    });
    this.live.read<Monitoring>('sync-monitoring', 'sync/monitoring', (m) => this.monitoring.set(m), { days: 7 });
  }

  protected refresh(): void {
    this.readJobs();
    this.readRuns();
    this.readFigures();
  }

  protected resolve(c: Conflict, keep: 'Asset360' | 'Source'): void {
    this.live.save(this.live.post(`sync/jobs/${c.jobId}/conflicts/${c.id}`, { keep }), () => this.toast.show(`${c.key}: ${keep === 'Source' ? `the ${c.systemCode}` : 'the Asset360'} values are kept`), () => this.refresh());
  }

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.counts();
      const n = (v: number | undefined) => (v === undefined ? '–' : num(v));
      return [
        { label: 'Total Sync Jobs', value: n(s?.totalSyncJobs), icon: Layers, tone: 'white' },
        { label: 'Active Jobs', value: n(s?.activeJobs), icon: CircleCheck, tone: 'white', ...(s?.setupNeeded ? { sub: `${num(s.setupNeeded)} still to set up` } : {}) },
        { label: 'Running Now', value: n(s?.runningNow), icon: RefreshCw, tone: 'white' },
        { label: 'Completed (24 Hrs)', value: n(s?.completed24Hours), icon: CircleCheck, tone: 'white' },
        { label: 'Failed (24 Hrs)', value: n(s?.failed24Hours), icon: TriangleAlert, tone: 'white' },
        { label: 'Data Synced (24 Hrs)', value: s ? compact(s.records24Hours) : '–', suffix: 'Records', icon: Database, tone: 'white' },
        { label: 'Success Rate', value: percent(s?.successRate24Hours), icon: CircleCheck, tone: 'white' }
      ];
    }
    const list = this.jobs();
    const newRuns = this.runs().length - SYNC_RUNS.length;
    return [
      { label: 'Total Sync Jobs', value: String(list.length), icon: Layers, tone: 'white' },
      { label: 'Active Jobs', value: String(list.filter((j) => j.enabled).length), icon: CircleCheck, tone: 'white' },
      { label: 'Running Now', value: String(list.filter((j) => j.result === 'Running').length), icon: RefreshCw, tone: 'white' },
      { label: 'Completed (24 Hrs)', value: num(COMPLETED_24H + this.runs().slice(0, Math.max(0, newRuns)).filter((r) => r.result === 'Success').length), icon: CircleCheck, tone: 'white' },
      { label: 'Failed (24 Hrs)', value: String(FAILED_24H), icon: TriangleAlert, tone: 'white' },
      { label: 'Data Synced (24 Hrs)', value: SYNCED_24H, suffix: 'Records', icon: Database, tone: 'white' },
      { label: 'Success Rate', value: SUCCESS_RATE, icon: CircleCheck, tone: 'white' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.jobs().filter((j) =>
      (!q || `${j.name} ${SOURCE_SYSTEMS[j.source] ?? j.source} ${j.target}`.toLowerCase().includes(q)) &&
      (!this.sourceFilter() || j.source === this.sourceFilter()) &&
      (!this.targetFilter() || j.target === this.targetFilter()) &&
      (!this.statusFilter() || this.statusOf(j) === this.statusFilter()));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil((this.api ? this.total() : this.filtered().length) / PAGE_SIZE)));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.jobs();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.api ? this.total() : this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return n ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n}` : 'Showing 0 of 0';
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly selected = computed(() => this.jobs().find((j) => j.id === this.selectedId()) ?? this.jobs()[0] ?? null);
  protected readonly visibleRuns = computed(() => (this.showAllRuns() ? this.scopedRuns() : this.scopedRuns().slice(0, 5)));

  protected statusOf(j: SyncJob): string {
    return !j.enabled ? 'Disabled' : j.row && !j.row.ready && j.result !== 'Running' ? 'Setup Needed' : j.result;
  }
  protected statusTone(j: SyncJob): string {
    return { Success: 'green', Running: 'blue', Failed: 'red', Partial: 'amber', 'Setup Needed': 'amber' }[this.statusOf(j)] ?? 'grey';
  }
  protected iconOf(j: SyncJob): LucideIconData {
    return JOB_ICONS[j.icon];
  }
  protected sourceName(j: SyncJob): string {
    return j.row?.sourceSystemName ?? SOURCE_SYSTEMS[j.source] ?? j.source;
  }
  protected logo(j: SyncJob): string {
    return j.row ? logoOf(j.row.sourceVendor ?? j.row.sourceSystemName, j.row.sourceSystemCode) : j.source;
  }
  protected targetName(t: string): string {
    return TARGET_MODULES[t] ?? t;
  }
  protected directionDetail(j: SyncJob): string {
    return j.direction === 'Bi-directional' ? 'Bi-directional (Create / Update)' : j.direction === 'Inbound' ? 'Inbound (Source → Asset360)' : 'Outbound (Asset360 → Source)';
  }

  protected setFilter(which: 'query' | 'source' | 'target' | 'status', value: string): void {
    ({ query: this.query, source: this.sourceFilter, target: this.targetFilter, status: this.statusFilter })[which].set(value);
    this.page.set(1);
  }

  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected toggleCheck(j: SyncJob, event: Event): void {
    event.stopPropagation();
    this.seen.set(j.id, j);
    const next = new Set(this.checked());
    if (next.has(j.id)) next.delete(j.id);
    else next.add(j.id);
    this.checked.set(next);
    this.selectedId.set(j.id);
  }

  protected toggleAll(): void {
    const next = new Set(this.checked());
    const all = this.allOnPageChecked();
    this.pageRows().forEach((r) => this.seen.set(r.id, r));
    this.pageRows().forEach((r) => (all ? next.delete(r.id) : next.add(r.id)));
    this.checked.set(next);
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.confirmDelete.set(null);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  // ===== Run now: job shows Running, then completes and is appended to Recent Sync Runs =====
  protected runNow(j: SyncJob): void {
    if (!j.enabled) {
      this.toast.show(`${j.name} is disabled — enable it to run`);
      return;
    }
    if (j.result === 'Running') {
      this.toast.show(`${j.name} is already running`);
      return;
    }
    if (this.api) {
      if (j.row && !j.row.ready) { this.toast.show(`${j.name} needs ${j.row.missing.join(', ')} first`); this.setupFor.set(j.id); return; }
      this.runAll([j]);
      return;
    }
    this.patch(j.id, { result: 'Running' });
    this.toast.show(`${j.name} started`);
    this.timers.push(setTimeout(() => {
      const records = randomInt(200, 30_000);
      const seconds = randomInt(30, 240);
      const time = runStamp();
      this.patch(j.id, { result: 'Success', lastRun: time });
      this.runs.update((list) => [{ time, job: j.name, records, result: 'Success', seconds }, ...list]);
      this.store.log('INFO', j.name, `Completed: ${num(records)} records`, seconds * 1000);
      this.toast.show(`${j.name} completed: ${num(records)} records in ${hms(seconds)}`);
    }, 1800));
  }

  protected runSelected(): void {
    const j = this.selected();
    if (j) this.runNow(j);
  }

  private runAll(jobs: SyncJob[]): void {
    if (!this.live.saving()) { jobs.forEach((j) => this.patch(j.id, { result: 'Running' })); this.toast.show(jobs.length === 1 ? `${jobs[0].name} started` : `${jobs.length} sync jobs started`); }
    this.live.runAll(jobs, () => this.refresh());
  }

  protected runChecked(): void {
    if (this.api) {
      const jobs = this.checkedJobs();
      const runnable = jobs.filter((j) => j.enabled && j.row?.ready && j.result !== 'Running');
      if (!runnable.length) { this.toast.show('Nothing to run – the selected jobs are disabled, running or not set up'); return; }
      if (runnable.length < jobs.length) this.toast.show(`${jobs.length - runnable.length} selected job(s) can't run now and are skipped`);
      this.runAll(runnable);
      this.checked.set(new Set());
      return;
    }
    this.jobs().filter((j) => this.checked().has(j.id)).forEach((j) => this.runNow(j));
    this.checked.set(new Set());
  }

  /** Checked jobs, also those seen on other pages */
  private readonly seen = new Map<string, SyncJob>();
  private checkedJobs(): SyncJob[] {
    this.jobs().forEach((j) => this.seen.set(j.id, j));
    return [...this.checked()].map((id) => this.seen.get(id)).filter((j): j is SyncJob => !!j);
  }

  protected toggleEnabled(j: SyncJob): void {
    if (this.api) {
      this.live.save(this.live.put(`sync/jobs/${j.id}/enabled`, { enabled: !j.enabled }), () => this.toast.show(`${j.name} ${j.enabled ? 'disabled' : 'enabled'}`), () => this.refresh());
      return;
    }
    this.patch(j.id, { enabled: !j.enabled });
    this.toast.show(`${j.name} ${j.enabled ? 'disabled' : 'enabled'}`);
  }

  /** Puts the records that failed to send back in the queue (jobs that send out only) */
  protected requeueFailed(j: SyncJob): void {
    this.menuFor.set(null);
    this.live.save(this.live.post<{ requeued: number }>(`sync/jobs/${j.id}/requeue-failed`), (r) =>
      this.toast.show(r.requeued ? `${j.name}: ${r.requeued} failed record(s) queued to send again` : `${j.name} has no failed records to send again`), () => this.refresh());
  }

  protected remove(j: SyncJob): void {
    if (this.api) {
      if (this.confirmDelete() !== j.id) { this.confirmDelete.set(j.id); return; }
      this.menuFor.set(null);
      this.live.save(this.live.remove(`sync/jobs/${j.id}`), () => {
        this.checked.update((ids) => new Set([...ids].filter((id) => id !== j.id)));
        this.toast.show(`${j.name} deleted`);
      }, () => this.refresh());
      return;
    }
    this.menuFor.set(null);
    this.jobs.update((list) => list.filter((x) => x.id !== j.id));
    if (this.selectedId() === j.id) this.selectedId.set(this.jobs()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${j.name} deleted`);
  }

  private patch(id: string, changes: Partial<SyncJob>): void {
    this.jobs.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  protected exportCsv(): void {
    if (this.api) {
      this.live.file('sync/export', 'data-sync-jobs.csv', { format: 'csv', ...(this.checked().size ? { ids: [...this.checked()].join(',') } : this.listParams()) });
      return;
    }
    const rows = this.checked().size ? this.jobs().filter((j) => this.checked().has(j.id)) : this.filtered();
    downloadCsv('data-sync-jobs', ['Sync Job Name', 'Source System', 'Target (Asset360)', 'Sync Type', 'Schedule', 'Last Run', 'Status'],
      rows.map((j) => [j.name, this.sourceName(j), j.target, j.direction, j.schedule, j.lastRun, this.statusOf(j)]));
  }

  // ===== Create / edit drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected form: JobForm = { ...EMPTY_FORM };
  protected readonly errors = signal<Record<string, string>>({});

  protected openCreate(): void {
    this.editingId.set(null);
    this.editing = null;
    this.form = { ...EMPTY_FORM };
    if (this.api) {
      const o = this.options();
      this.form = { ...EMPTY_FORM, source: '', target: '', dataScope: o.dataScopes[0] ?? 'All Records', retryPolicy: o.retryPolicies.find((r) => r.startsWith('3 ')) ?? o.retryPolicies[0] ?? 'No Retry' };
      this.form.conflictRule = o.conflictRules[0]?.value ?? '';
    }
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected openEdit(j: SyncJob | null): void {
    if (!j) return;
    if (this.api) { this.live.read<{ job: ApiJob & { watermarkField: string | null; watermarkParam: string | null } }>('sync-job', `sync/jobs/${j.id}`, ({ job }) => this.fill(j, job)); return; }
    this.editingId.set(j.id);
    const { name, icon, source, target, direction, schedule, conflictRule, dataScope, fields, filters, retryPolicy, enabled } = j;
    this.form = { name, icon, source, target, direction, schedule, conflictRule, dataScope, fields, filters, retryPolicy, enabled, entity: '', changeField: '', changeParam: '' };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  /** The job being edited, as the server has it: what the form doesn't show is sent back */
  protected editing: ApiJob | null = null;

  private fill(j: SyncJob, job: ApiJob & { watermarkField: string | null; watermarkParam: string | null }): void {
    this.editingId.set(j.id);
    this.editing = job;
    this.form = {
      name: j.name, icon: j.icon, source: job.systemId, target: job.targetModule ?? '', direction: j.direction, schedule: j.schedule, conflictRule: job.conflictRule, dataScope: j.dataScope, fields: j.fields,
      filters: j.filters, retryPolicy: j.retryPolicy, enabled: j.enabled, entity: job.entity, changeField: job.watermarkField ?? '', changeParam: job.watermarkParam ?? ''
    };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  /** Choosing the data object also proposes its module and a name */
  protected chooseEntity(name: string): void {
    this.form.entity = name;
    this.form.target = this.options().dataObjects.find((d) => d.name === name)?.module ?? this.form.target;
    if (!this.form.name.trim() && name) this.form.name = `${name} Sync`;
  }

  /** The list, and the job's own value when it isn't one of them */
  protected withOwn(list: string[], own: string): string[] {
    return !own || list.includes(own) ? list : [own, ...list];
  }

  protected entities(): string[] {
    return this.withOwn(this.options().dataObjects.map((d) => d.name), this.form.entity);
  }

  private saveJob(): void {
    const f = this.form;
    const job = this.editing;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Job name is required';
    if (!f.source) errors['source'] = 'Choose the source system';
    if (!f.entity) errors['entity'] = 'Choose what is synced';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const data = this.options().dataObjects.find((d) => d.name === f.entity);
    const changes = job && (f.dataScope === 'Changed Records Only' || f.conflictRule === 'LatestUpdate');
    const body = {
      ...(job ? { code: job.code, description: job.description, endpointCode: job.endpointCode, outboundEndpointCode: job.outboundEndpointCode } : {}),
      name: f.name.trim(), systemId: f.source, direction: f.direction, entity: f.entity, recordType: job && job.entity === f.entity ? job.recordType : data?.recordType ?? f.entity, targetModule: f.target,
      conflictRule: f.conflictRule, schedule: f.schedule, scheduleTimeZone: job ? job.scheduleTimeZone : timeZone(), dataScope: f.dataScope, retryPolicy: f.retryPolicy, filterText: f.filters.trim() || 'None',
      enabled: f.enabled, ...(changes ? { watermarkField: f.changeField.trim(), watermarkParam: f.changeParam.trim() } : {})
    };
    this.live.save(job ? this.live.put<{ id: string }>(`sync/jobs/${job.id}`, body) : this.live.post<{ id: string }>('sync/jobs', body), (saved) => {
      this.drawerOpen.set(false);
      this.selectedId.set(saved.id);
      if (job) this.toast.show(`${body.name} updated`);
      else {
        this.toast.show(`Sync job "${body.name}" created – now map its fields`);
        this.page.set(1);
        this.setupFor.set(saved.id);
      }
      this.refresh();
    });
  }

  protected save(): void {
    if (this.api) { this.saveJob(); return; }
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Job name is required';
    else if (this.jobs().some((j) => j.id !== this.editingId() && j.name.toLowerCase() === f.name.trim().toLowerCase())) errors['name'] = 'A sync job with this name already exists';
    if (!f.dataScope.trim()) errors['scope'] = 'Data scope is required';
    if (!(f.fields >= 1)) errors['fields'] = 'At least one mapped field';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const { entity: _entity, changeField: _field, changeParam: _param, ...shown } = f;
    const values = { ...shown, name: f.name.trim(), dataScope: f.dataScope.trim(), filters: f.filters.trim() || 'None' };
    const id = this.editingId();
    if (id) {
      this.patch(id, values);
      this.toast.show(`${values.name} updated`);
    } else {
      const max = Math.max(0, ...this.jobs().map((j) => Number(j.id.replace(/\D/g, '')) || 0));
      const newId = `SYN-${String(max + 1).padStart(3, '0')}`;
      this.jobs.update((list) => [{ id: newId, ...values, lastRun: '—', result: 'Success' }, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.toast.show(`Sync job "${values.name}" created`);
    }
    this.drawerOpen.set(false);
  }
}

/** "20 Nov, 14:30" for now */
function runStamp(): string {
  const d = new Date();
  return `${d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}
