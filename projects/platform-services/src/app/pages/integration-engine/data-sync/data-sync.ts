import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowLeftRight, ArrowRight, Box, Building2, CalendarDays, ChartNoAxesColumnIncreasing, ChevronLeft, ChevronRight, CircleCheck, Clock, Database,
  EllipsisVertical, Layers, Leaf, LucideAngularModule, LucideIconData, MapPin, Package, Pencil, Play, Plus, RefreshCw, Search, Settings, ShieldCheck,
  TriangleAlert, User, Wrench, X, ArrowLeft, Workflow
} from 'lucide-angular';
import { CartesianChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num } from '../../../kit';
import { IeLogo, IeSectionKey, IeTabs, hms, ieCrumbs, randomInt } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  COMPLETED_24H, CONFLICT_RULES, DIRECTIONS, FAILED_24H, FLOW_STEPS, ICON_CHOICES, JobIcon, MONITOR_LABELS, MONITOR_RECORDS, MONITOR_SUCCESS,
  RETRY_POLICIES, SCHEDULES, SOURCE_SYSTEMS, SUCCESS_RATE, SUMMARY, SYNCED_24H, SYNC_JOBS, SYNC_RUNS, SyncDirection, SyncJob, SyncRun, TARGET_MODULES
} from './data-sync.data';

interface JobForm {
  name: string; icon: JobIcon; source: string; target: string; direction: SyncDirection; schedule: string;
  conflictRule: string; dataScope: string; fields: number; filters: string; retryPolicy: string; enabled: boolean;
}

const EMPTY_FORM: JobForm = {
  name: '', icon: 'asset', source: 'SAP', target: 'Asset360', direction: 'Inbound', schedule: 'Hourly', conflictRule: CONFLICT_RULES[0],
  dataScope: 'All Records', fields: 10, filters: 'None', retryPolicy: RETRY_POLICIES[0], enabled: true
};
const PAGE_SIZE = 5;
const JOB_ICONS: Record<JobIcon, LucideIconData> = {
  people: User, asset: Box, location: Building2, workorder: Wrench, attendance: CalendarDays, finance: Database, inventory: Package, environment: Leaf, security: ShieldCheck
};

@Component({
  selector: 'sps-integration-data-sync',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, IeTabs, IeSection, IeLogo],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './data-sync.css'],
  templateUrl: './data-sync.html',
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class DataSyncPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);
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
  protected readonly sources = Object.keys(SOURCE_SYSTEMS);
  protected readonly targets = Object.keys(TARGET_MODULES);
  protected readonly schedules = SCHEDULES;
  protected readonly directions = DIRECTIONS;
  protected readonly conflictRules = CONFLICT_RULES;
  protected readonly retryPolicies = RETRY_POLICIES;
  protected readonly iconChoices = ICON_CHOICES;
  protected readonly flowSteps = FLOW_STEPS;
  protected readonly summary = SUMMARY;
  protected readonly monitorLabels = MONITOR_LABELS;
  protected readonly monitorSeries = [
    { name: 'Records Synced', values: MONITOR_RECORDS, color: RA_COLORS.violet, type: 'bar' as const },
    { name: 'Success Rate', values: MONITOR_SUCCESS, color: RA_COLORS.purple, type: 'line' as const, axis: 'right' as const }
  ];
  protected readonly pctFormat = (v: number) => `${num(v, 0)}%`;

  protected readonly jobs = signal<SyncJob[]>(SYNC_JOBS.map((j) => ({ ...j })));
  protected readonly runs = signal<SyncRun[]>(SYNC_RUNS.map((r) => ({ ...r })));
  /** Runs in the header date range (run times carry no year; the demo data is 2026) */
  protected readonly scopedRuns = computed(() => this.dateScope.filter(this.runs(), (r) => r.time.replace(/^(\d{1,2} [A-Za-z]{3}),/, '$1 2026,')));
  protected readonly selectedId = signal('SYN-001');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly query = signal('');
  protected readonly sourceFilter = signal('');
  protected readonly targetFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly showAllRuns = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.timers.forEach(clearTimeout));
  }

  protected readonly kpis = computed<Kpi[]>(() => {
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
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return n ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n}` : 'Showing 0 of 0';
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly selected = computed(() => this.jobs().find((j) => j.id === this.selectedId()) ?? this.jobs()[0] ?? null);
  protected readonly visibleRuns = computed(() => (this.showAllRuns() ? this.scopedRuns() : this.scopedRuns().slice(0, 5)));

  protected statusOf(j: SyncJob): string {
    return j.enabled ? j.result : 'Disabled';
  }
  protected statusTone(j: SyncJob): string {
    return !j.enabled ? 'grey' : j.result === 'Success' ? 'green' : j.result === 'Running' ? 'blue' : 'red';
  }
  protected iconOf(j: SyncJob): LucideIconData {
    return JOB_ICONS[j.icon];
  }
  protected sourceName(s: string): string {
    return SOURCE_SYSTEMS[s] ?? s;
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
    const next = new Set(this.checked());
    if (next.has(j.id)) next.delete(j.id);
    else next.add(j.id);
    this.checked.set(next);
    this.selectedId.set(j.id);
  }

  protected toggleAll(): void {
    const next = new Set(this.checked());
    const all = this.allOnPageChecked();
    this.pageRows().forEach((r) => (all ? next.delete(r.id) : next.add(r.id)));
    this.checked.set(next);
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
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

  protected runChecked(): void {
    this.jobs().filter((j) => this.checked().has(j.id)).forEach((j) => this.runNow(j));
    this.checked.set(new Set());
  }

  protected toggleEnabled(j: SyncJob): void {
    this.patch(j.id, { enabled: !j.enabled });
    this.toast.show(`${j.name} ${j.enabled ? 'disabled' : 'enabled'}`);
  }

  protected remove(j: SyncJob): void {
    this.jobs.update((list) => list.filter((x) => x.id !== j.id));
    if (this.selectedId() === j.id) this.selectedId.set(this.jobs()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${j.name} deleted`);
  }

  private patch(id: string, changes: Partial<SyncJob>): void {
    this.jobs.update((list) => list.map((x) => (x.id === id ? { ...x, ...changes } : x)));
  }

  protected exportCsv(): void {
    const rows = this.checked().size ? this.jobs().filter((j) => this.checked().has(j.id)) : this.filtered();
    downloadCsv('data-sync-jobs', ['Sync Job Name', 'Source System', 'Target (Asset360)', 'Sync Type', 'Schedule', 'Last Run', 'Status'],
      rows.map((j) => [j.name, this.sourceName(j.source), j.target, j.direction, j.schedule, j.lastRun, this.statusOf(j)]));
  }

  // ===== Create / edit drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected form: JobForm = { ...EMPTY_FORM };
  protected readonly errors = signal<Record<string, string>>({});

  protected openCreate(): void {
    this.editingId.set(null);
    this.form = { ...EMPTY_FORM };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected openEdit(j: SyncJob | null): void {
    if (!j) return;
    this.editingId.set(j.id);
    const { name, icon, source, target, direction, schedule, conflictRule, dataScope, fields, filters, retryPolicy, enabled } = j;
    this.form = { name, icon, source, target, direction, schedule, conflictRule, dataScope, fields, filters, retryPolicy, enabled };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected save(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Job name is required';
    else if (this.jobs().some((j) => j.id !== this.editingId() && j.name.toLowerCase() === f.name.trim().toLowerCase())) errors['name'] = 'A sync job with this name already exists';
    if (!f.dataScope.trim()) errors['scope'] = 'Data scope is required';
    if (!(f.fields >= 1)) errors['fields'] = 'At least one mapped field';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const values = { ...f, name: f.name.trim(), dataScope: f.dataScope.trim(), filters: f.filters.trim() || 'None' };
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
