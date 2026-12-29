import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { AuthService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Bell,
  Box,
  ChartColumn,
  CircleAlert,
  CircleCheck,
  CircleX,
  ClipboardList,
  Clock,
  Copy,
  Download,
  Eye,
  FileText,
  Flag,
  Headset,
  LayoutGrid,
  List,
  Mail,
  Network,
  Pencil,
  Plus,
  Power,
  RotateCcw,
  Search,
  Settings,
  SquareCheck,
  Timer,
  Trash2,
  Wrench,
  X,
  Check,
} from 'lucide-angular';
import { ApplicableFor, SlaEscalation, SlaPriority, SlaRecord, SlaRule, SlaType } from './sla.model';
import { ApiSla, SlaEngineSummary, SlaInstance, SlaManagementApiService, SlaSummary } from './sla-management-api.service';
type DetailTab = 'general' | 'rules' | 'applicability' | 'escalation' | 'performance' | 'history';

/** Today as 'YYYY-MM-DD', for the "expiring in 30 days" count. */
const TODAY = ((d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`)(new Date());

const rules = (resp: number, ack: number, res: number, close: number, hours = '24 x 7'): SlaRule[] => [
  { stage: 'Response Time', targetMin: resp, measureFrom: 'Ticket Creation', businessHours: hours },
  { stage: 'Acknowledgement', targetMin: ack, measureFrom: 'Ticket Creation', businessHours: hours },
  { stage: 'Resolution Time', targetMin: res, measureFrom: 'Response Time', businessHours: hours },
  { stage: 'Closure Time', targetMin: close, measureFrom: 'Resolution Time', businessHours: hours },
];

const esc = (a: number, b: number, c: number, ...to: string[]): SlaEscalation[] =>
  [a, b, c].map((afterMin, i) => ({ level: i + 1, afterMin, escalateTo: to[i], email: true, push: true }));

const sla = (r: Partial<SlaRecord> & Pick<SlaRecord, 'code' | 'name' | 'type' | 'applicableTo' | 'priority' | 'responseMin' | 'resolutionMin' | 'compliance'>): SlaRecord => ({
  category: 'General', status: 'Active', owner: 'Maintenance', description: '', validUntil: '', rules: rules(r.responseMin, 10, r.resolutionMin, 15), assetTypes: [], locations: [],
  departments: ['Maintenance'], applicableFor: [], escalations: esc(15, 30, 60, 'Team Lead', 'Maintenance Manager', 'Operations Head'), totalTickets: 0, breached: 0, avgResponseMin: 0, avgResolutionMin: 0, ...r,
});

function blank(type: SlaType = 'Maintenance'): SlaRecord {
  return sla({ code: '', name: '', type, applicableTo: 'All Assets', priority: 'Medium', responseMin: 60, resolutionMin: 480, compliance: 0, status: 'Active' });
}

@Component({
  selector: 'app-sla-management',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './sla-management.html',
  styleUrls: ['../job-templates/job-master.css', './sla-management.css', '../shared/wip-purple-theme.css'],
})
export class SlaManagement implements OnDestroy {
  private readonly api = inject(SlaManagementApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly icons = {
    Bell, Box, ChartColumn, Check, CircleAlert, CircleCheck, CircleX, ClipboardList, Clock, Copy, Download, Eye, FileText, Flag, Headset, LayoutGrid, List, Mail, Network, Pencil,
    Plus, Power, RotateCcw, Search, Settings, SquareCheck, Timer, Trash2, Wrench, X,
  };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'general', label: 'General' }, { key: 'rules', label: 'SLA Rules & Targets' }, { key: 'applicability', label: 'Applicability' },
    { key: 'escalation', label: 'Escalation & Notifications' }, { key: 'performance', label: 'Performance & Compliance' }, { key: 'history', label: 'Review & History' },
  ];
  /** Option lists: these defaults plus the values the API returns (filter-options). */
  types: SlaType[] = ['Maintenance', 'Inspection', 'Operations', 'Service Request'];
  readonly priorities: SlaPriority[] = ['Low', 'Medium', 'High', 'Critical'];
  assetTypeOptions = ['Generator', 'Chiller', 'HVAC', 'Conveyor', 'CNC', 'Boiler', 'Pressure Vessel'];
  locationOptions: string[] = [];
  departments = ['Maintenance', 'Quality', 'Production', 'Facilities', 'Logistics'];
  categories = ['Preventive', 'Breakdown / Corrective', 'Regulatory', 'Execution', 'Service', 'General'];
  appliesTo = ['All Equipment', 'All Assets', 'Critical Assets', 'Regulatory Assets', 'Production Lines'];
  applicableOptions: ApplicableFor[] = ['Breakdown (Unplanned)', 'Preventive', 'Inspection'];
  escalateToOptions = ['Team Lead', 'Maintenance Manager', 'Operations Head', 'Plant Manager'];
  measureOptions = ['Ticket Creation', 'Response Time', 'Resolution Time'];
  hourOptions = ['24 x 7', '16 x 6', '8 x 5'];
  readonly ringLen = 2 * Math.PI * 52;

  slas: ApiSla[] = [];
  /** KPI counts from GET /api/sla-masters/summary. */
  summary: SlaSummary | null = null;
  loading = false;
  error = '';
  /** A write is running; action buttons are disabled. */
  busy = false;

  search = '';
  fType = '';
  fAsset = '';
  fDept = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = true;
  selected = new Set<string>();
  menuFor = '';

  openCode: string | null = null;
  tab: DetailTab = 'general';
  draft: SlaRecord | null = null;
  /** Eye icon opens the details read-only; the pencil (or Edit) unlocks them. */
  readOnly = false;
  /** Which chip list shows its "add" picker. */
  addingChip: '' | 'assetTypes' | 'locations' | 'departments' = '';

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.types = merge(this.types, o.slaTypes) as SlaType[];
        this.appliesTo = merge(this.appliesTo, o.applicableTo);
        this.departments = merge(this.departments, o.departments);
        this.assetTypeOptions = merge(this.assetTypeOptions, o.assetTypes);
        this.locationOptions = merge(this.locationOptions, o.locations);
        this.categories = merge(this.categories, o.serviceCategories);
        this.applicableOptions = merge(this.applicableOptions, o.applicableFor) as ApplicableFor[];
        this.measureOptions = merge(this.measureOptions, o.measureFrom);
        this.hourOptions = merge(this.hourOptions, o.businessHours);
        this.escalateToOptions = merge(this.escalateToOptions, o.escalateTo);
      },
      error: () => undefined,
    });
    this.load();
    this.api.instanceTypes().pipe(takeUntilDestroyed()).subscribe({ next: (t) => (this.instTypes = t ?? []), error: () => (this.instTypes = []) });
    this.loadInstances();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the SLAs (GET /api/sla-masters) and the KPI counts. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => {
        this.slas = list;
        this.loading = false;
      },
      error: (err) => {
        this.slas = [];
        this.error = this.auth.errorMessage(err, 'Could not load SLAs. Check that the WIP service is running.');
        this.loading = false;
      },
    });
    this.loadSummary();
  }

  private loadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.summary = s), error: () => (this.summary = null) });
  }

  /** Runs a write, puts the API's copy in the list, refreshes the KPIs and shows a toast. */
  private run(call: Observable<ApiSla>, done: (s: ApiSla) => string, fail: string, after?: (s: ApiSla) => void): void {
    if (this.busy) return;
    this.busy = true;
    this.menuFor = '';
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        const at = this.slas.findIndex((x) => x.uid === saved.uid);
        this.slas = at >= 0 ? this.slas.map((x, i) => (i === at ? saved : x)) : [...this.slas, saved];
        this.loadSummary();
        after?.(saved);
        this.showToast(done(saved));
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      },
    });
  }

  // ===== Counts =====
  get total(): number { return this.summary?.totalSlas ?? this.slas.length; }
  get activeCount(): number { return this.summary?.active ?? this.slas.filter((s) => s.status === 'Active').length; }
  get expiring(): number {
    if (this.summary) return this.summary.expiring;
    const [y, m, d] = TODAY.split('-').map(Number);
    const limit = new Date(y, m - 1, d + 30).getTime();
    const now = new Date(y, m - 1, d).getTime();
    return this.slas.filter((s) => {
      if (!s.validUntil) return false;
      const [yy, mm, dd] = s.validUntil.split('-').map(Number);
      const t = new Date(yy, mm - 1, dd).getTime();
      return t >= now && t <= limit;
    }).length;
  }
  get breachedCount(): number { return this.summary?.breachedSlas ?? this.slas.filter((s) => s.breached > 0).length; }
  get overall(): number {
    if (this.summary) return this.summary.overallCompliance ?? 0;
    const t = this.slas.reduce((n, s) => n + s.totalTickets, 0);
    const b = this.slas.reduce((n, s) => n + s.breached, 0);
    return t ? Math.round(((t - b) / t) * 1000) / 10 : 0;
  }
  get open(): ApiSla | undefined { return this.slas.find((s) => s.code === this.openCode); }

  // ===== Filtering =====
  get assetFilterOptions(): string[] { return [...new Set(this.slas.flatMap((s) => s.assetTypes))]; }
  get filtered(): ApiSla[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.slas.filter((s) =>
      (!q || `${s.code} ${s.name} ${s.type} ${s.category} ${s.applicableTo}`.toLowerCase().includes(q)) && (!this.fType || s.type === this.fType) &&
      (!this.fAsset || s.assetTypes.includes(this.fAsset)) && (!this.fDept || s.departments.includes(this.fDept)) && (!this.fStatus || s.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.code.localeCompare(b.code));
  }
  resetFilters(): void { this.search = this.fType = this.fAsset = this.fDept = this.fStatus = ''; }

  typeIcon(t: SlaType) { return { Maintenance: this.icons.Wrench, Inspection: this.icons.ClipboardList, Operations: this.icons.Settings, 'Service Request': this.icons.Headset }[t]; }
  prioClass(p: SlaPriority): string { return 'pr--' + p.toLowerCase(); }
  barClass(c: number): string { return c >= 97 ? 'bar--good' : c >= 95 ? 'bar--ok' : 'bar--low'; }

  /** "30 min", "4 hrs", "1 hr". */
  fmtMin(m: number): string {
    if (m < 60) return `${m} min`;
    const h = m / 60;
    return Number.isInteger(h) ? `${h} ${h === 1 ? 'hr' : 'hrs'}` : `${Math.floor(h)} hr ${m % 60} min`;
  }
  /** "15 Minutes", "2 Hours". */
  fmtLong(m: number): string {
    if (m < 60 || m % 60) return `${m} Minutes`;
    return `${m / 60} ${m === 60 ? 'Hour' : 'Hours'}`;
  }
  ruleIcon(stage: SlaRule['stage']) { return { 'Response Time': this.icons.Timer, Acknowledgement: this.icons.CircleCheck, 'Resolution Time': this.icons.Wrench, 'Closure Time': this.icons.Flag }[stage]; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((s) => this.selected.has(s.code)); }
  toggleAll(on: boolean): void { this.filtered.forEach((s) => (on ? this.selected.add(s.code) : this.selected.delete(s.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  private clone_(s: SlaRecord): SlaRecord {
    return { ...s, rules: s.rules.map((r) => ({ ...r })), escalations: s.escalations.map((e) => ({ ...e })), assetTypes: [...s.assetTypes], locations: [...s.locations], departments: [...s.departments], applicableFor: [...s.applicableFor] };
  }

  view_(s: SlaRecord, readOnly = false): void {
    this.readOnly = readOnly;
    this.openCode = s.code;
    this.tab = 'general';
    this.addingChip = '';
    this.draft = this.clone_(s);
    const uid = (s as ApiSla).uid;
    if (uid) {
      this.api.history(uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (history) => (this.slas = this.slas.map((x) => (x.uid === uid ? { ...x, history } : x))),
        error: () => undefined,
      });
    }
    setTimeout(() => document.getElementById('sla-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }
  get descLength(): number { return this.draft?.description.length ?? 0; }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter an SLA name.', true);
    if (!o.uid) return;
    this.run(this.api.update(o.uid, { ...d, name: d.name.trim() }), (s) => `${s.name} saved.`, 'Could not save the SLA.', (s) => {
      this.readOnly = true;
      this.draft = this.clone_(s);
    });
  }

  /** POST /{id}/duplicate; the API assigns the new code. */
  duplicate(s: ApiSla): void {
    if (!s.uid) return;
    this.run(this.api.duplicate(s.uid, `${s.name} (Copy)`), (c) => `Cloned as ${c.code}.`, 'Could not clone the SLA.', (c) => this.view_(c));
  }

  /** PATCH /{id}/status. */
  toggleActive(s: ApiSla): void {
    if (!s.uid) return;
    const next = s.status === 'Active' ? 'Inactive' : 'Active';
    this.run(this.api.setStatus(s.uid, next), (x) => `${x.name} ${x.status === 'Active' ? 'activated' : 'deactivated'}.`, 'Could not change the SLA status.', (x) => {
      if (this.draft && this.draft.code === x.code) this.draft.status = x.status;
    });
  }

  /** DELETE /{id} (refused while a job template uses the SLA). */
  remove(s: ApiSla): void {
    if (!s.uid || this.busy || !confirm(`Delete ${s.code} – ${s.name}?`)) return;
    this.busy = true;
    this.menuFor = '';
    this.api.remove(s.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.slas = this.slas.filter((x) => x.uid !== s.uid);
        this.selected.delete(s.code);
        if (this.openCode === s.code) this.closeDetail();
        this.loadSummary();
        this.showToast(`${s.name} deleted.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not delete the SLA.'), true);
      },
    });
  }

  // ===== Chips =====
  chipOptions(list: 'assetTypes' | 'locations' | 'departments'): string[] {
    const all = { assetTypes: this.assetTypeOptions, locations: this.locationOptions, departments: this.departments }[list];
    return all.filter((x) => !this.draft?.[list].includes(x));
  }
  removeChip(list: 'assetTypes' | 'locations' | 'departments', v: string): void { if (this.draft && !this.readOnly) this.draft[list] = this.draft[list].filter((x) => x !== v); }
  addChip(list: 'assetTypes' | 'locations' | 'departments', v: string): void {
    if (this.draft && v) this.draft[list] = [...this.draft[list], v];
    this.addingChip = '';
  }
  hasApplicable(a: ApplicableFor): boolean { return !!this.draft?.applicableFor.includes(a); }
  toggleApplicable(a: ApplicableFor, on: boolean): void {
    if (!this.draft) return;
    this.draft.applicableFor = on ? [...this.draft.applicableFor, a] : this.draft.applicableFor.filter((x) => x !== a);
  }

  // ===== Performance =====
  get withinSla(): number { const o = this.open; return o ? o.totalTickets - o.breached : 0; }
  get ringOffset(): number { return this.ringLen * (1 - (this.open?.compliance ?? 0) / 100); }

  // ===== Add =====
  createOpen = false;
  addDraft: SlaRecord = blank();
  showErrors = false;

  openAdd(): void {
    this.addDraft = blank();
    this.showErrors = false;
    this.createOpen = true;
  }

  createSla(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || !(Number(d.responseMin) > 0) || !(Number(d.resolutionMin) > 0)) return;
    const body: SlaRecord = { ...d, name: d.name.trim(), rules: rules(Number(d.responseMin), 10, Number(d.resolutionMin), 15) };
    this.run(this.api.create(body), (c) => `${c.name} created as ${c.code}.`, 'Could not create the SLA.', (c) => {
      this.createOpen = false;
      this.view_(c);
    });
  }

  // ===== Export =====
  /** Server CSV (GET /api/sla-masters/export) with the current filters. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    this.api.exportCsv({ search: this.search.trim(), slaType: this.fType, assetType: this.fAsset, department: this.fDept, status: this.fStatus })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          this.busy = false;
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = `slas-${new Date().toISOString().slice(0, 10).replace(/-/g, '')}.csv`;
          a.click();
          URL.revokeObjectURL(url);
        },
        error: (err) => {
          this.busy = false;
          this.showToast(this.auth.errorMessage(err, 'Could not export SLAs.'), true);
        },
      });
  }

  // ===== SLA instances (GET /api/wip-sla/…): running clocks the engine applied to jobs, stages, queues … =====
  instTypes: string[] = [];
  readonly instStates = ['Running', 'Warning', 'Breached', 'Met', 'MissedClosed', 'Excluded'];
  instType = '';
  instState = '';
  instOpenOnly = true;
  instPage = 1;
  readonly instPageSize = 20;
  instances: SlaInstance[] = [];
  instTotal = 0;
  instLoading = false;
  instError = '';
  engine: SlaEngineSummary | null = null;

  /** Engine minutes are fractional; shown rounded. */
  mins(m: number): string { return this.fmtMin(Math.round(m ?? 0)); }

  get instPages(): number { return Math.max(1, Math.ceil(this.instTotal / this.instPageSize)); }

  loadInstances(page = 1): void {
    this.instPage = page;
    this.instLoading = true;
    this.instError = '';
    this.api.instances({ type: this.instType, state: this.instState, openOnly: this.instOpenOnly, page, pageSize: this.instPageSize })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.instances = r.items ?? [];
          this.instTotal = r.totalCount ?? 0;
          this.instLoading = false;
        },
        error: (err) => {
          this.instances = [];
          this.instError = this.auth.errorMessage(err, 'Could not load SLA instances.');
          this.instLoading = false;
        },
      });
    this.api.instanceSummary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (s) => (this.engine = s),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the SLA instance summary.'), true),
    });
  }

  /** Re-evaluates running clocks now (POST /api/wip-sla/evaluate). */
  evaluateInstances(): void {
    if (this.busy) return;
    this.busy = true;
    this.api.evaluate().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.busy = false;
        this.showToast(`${r.updated} SLA instance(s) updated.`);
        this.loadInstances(this.instPage);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not evaluate SLA instances.'), true);
      },
    });
  }

  /** Takes an instance out of compliance (POST /api/wip-sla/instances/{id}/exclude); the API requires a reason. */
  excludeInstance(i: SlaInstance): void {
    if (this.busy) return;
    const reason = prompt(`Reason for excluding ${i.slaName ?? i.slaType} on ${i.jobOrderNo ?? i.subjectRef ?? 'this record'}:`)?.trim();
    if (!reason) return;
    this.busy = true;
    this.api.exclude(i.id, reason).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.showToast('SLA instance excluded.');
        this.loadInstances(this.instPage);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not exclude the SLA instance.'), true);
      },
    });
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; this.addingChip = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}

function merge(base: string[], extra: string[]): string[] {
  return [...base, ...extra.filter((x) => !!x && !base.some((b) => b.toLowerCase() === x.toLowerCase()))];
}
