import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  Award,
  CalendarCheck,
  CalendarPlus,
  ChartColumn,
  Check,
  ChevronDown,
  CircleCheck,
  CirclePause,
  Coins,
  Download,
  ExternalLink,
  Eye,
  IdCard,
  LayoutGrid,
  List,
  Mail,
  MapPin,
  Pencil,
  Phone,
  Plus,
  Settings,
  RotateCcw,
  Search,
  User,
  UserCheck,
  Users,
  Wrench,
  X,
  Truck,
  Building2,
  ClipboardList,
  Trash2,
  TriangleAlert,
} from 'lucide-angular';
import { forkJoin } from 'rxjs';
import { AuthService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Allocation, Availability, DayState, ResourceRecord, ResourceType } from './resource.model';
import {
  AllocationConflict,
  AssetAllocation,
  ResourceAllocationRow,
  ResourceLeave,
  ResourceOptions,
  ResourceSummary,
  ResourcesApiService,
  ResourceUtilization,
  UtilizationReport,
} from './resources-api.service';
import { ApiJobOrder, JobOrdersApiService } from '../job-orders/job-orders-api.service';

type DetailTab = 'overview' | 'assignments' | 'skills' | 'availability' | 'utilization' | 'cost' | 'documents' | 'history';

/** The schedule strip starts today. */
const SCHEDULE_START = new Date().toISOString().slice(0, 10);
const DAY = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

const make = (r: Partial<ResourceRecord> & Pick<ResourceRecord, 'code' | 'name' | 'type' | 'category' | 'role' | 'location' | 'availability' | 'utilization'>): ResourceRecord => ({
  department: 'Operations', reportingTo: '', contact: '', email: '', status: 'Active', skills: [], certifications: [],
  schedule: ['Available', 'Available', 'Available', 'Available', 'Available', 'Available', 'Available'], allocations: [], assignedHours: 0, availableHours: 160,
  productiveHours: 0, efficiency: 0, costType: 'Internal', hourlyRate: 0, overtimeRate: 0, costCenter: '', ...r,
});

function blank(): ResourceRecord {
  return make({ code: '', name: '', type: 'Person', category: 'Technician', role: '', location: '', availability: 'Available', utilization: 0 });
}

@Component({
  selector: 'app-resources',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './resources.html',
  styleUrls: ['../job-templates/job-master.css', './resources.css', '../shared/wip-purple-theme.css'],
})
export class Resources implements OnDestroy {
  readonly icons = {
    Award, Building2, CalendarCheck, CalendarPlus, ChartColumn, Check, ChevronDown, CircleCheck, CirclePause, ClipboardList, Coins, Download, ExternalLink, Eye, IdCard,
    LayoutGrid, List, Mail, MapPin, Pencil, Phone, Plus, RotateCcw, Search, Settings, Trash2, TriangleAlert, Truck, User, UserCheck, Users, Wrench, X,
  };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'assignments', label: 'Assignments & Allocation' }, { key: 'skills', label: 'Skills & Certifications' },
    { key: 'availability', label: 'Availability & Schedule' }, { key: 'utilization', label: 'Utilization & Performance' }, { key: 'cost', label: 'Cost & Rates' },
    { key: 'documents', label: 'Documents' }, { key: 'history', label: 'History' },
  ];
  readonly types: ResourceType[] = ['Person', 'Equipment', 'Tool', 'Facility'];
  categories = ['Technician', 'Supervisor', 'Material Handling', 'Inspection Tool', 'Production'];
  readonly availabilities: Availability[] = ['Available', 'On Job', 'In Use', 'On Leave', 'In Maintenance'];
  departments = ['Operations', 'Logistics', 'Quality', 'Production', 'Maintenance'];

  private readonly api = inject(ResourcesApiService);
  private readonly auth = inject(AuthService);

  resources: ResourceRecord[] = [];
  options: ResourceOptions | null = null;
  loading = false;
  error = '';
  /** A write is in flight; action buttons are disabled. */
  busy = false;

  /** Locations and reporting people from the API's filter options plus the loaded resources. */
  get locations(): string[] { return [...new Set([...(this.options?.locations ?? []), ...this.resources.map((r) => r.location)].filter(Boolean))]; }
  get people(): string[] {
    return [...new Set([...(this.options?.reportingTo ?? []).map((p) => p.resourceName), ...this.resources.map((r) => r.reportingTo)].filter(Boolean))];
  }

  constructor() { this.load(); }

  load(openCode: string | null = this.openCode): void {
    this.loading = true;
    this.error = '';
    forkJoin({ list: this.api.list(), options: this.api.options(), summary: this.api.summary() }).subscribe({
      next: ({ list, options, summary }) => {
        this.resources = list;
        this.options = options;
        this.summary = summary;
        if (options.categories.length) this.categories = [...new Set([...this.categories, ...options.categories])];
        if (options.departments.length) this.departments = [...new Set([...this.departments, ...options.departments])];
        this.loading = false;
        const o = openCode ? list.find((r) => r.code === openCode) : undefined;
        if (o) this.view_(o, this.readOnly, false);
        else if (openCode) this.closeDetail();
      },
      error: (err) => {
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load resources.');
      },
    });
  }

  search = '';
  fType = '';
  fCategory = '';
  fAvail = '';
  fLocation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortKey: 'code' | 'name' = 'code';
  sortAsc = true;
  selected = new Set<string>();
  addMenu = false;

  openCode: string | null = null;
  tab: DetailTab = 'overview';
  /** Working copy of the open resource; written back on Save. */
  draft: ResourceRecord | null = null;
  /** Eye icon opens the details read-only; the pencil (or Edit) unlocks them. */
  readOnly = false;
  newSkill: string | null = null;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Counts =====
  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteResources(): ResourceRecord[] {
    return this.resources.filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location));
  }
  /** Close an open resource that the new site no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    untracked(() => { if (this.openCode && !this.siteResources.some((r) => r.code === this.openCode)) this.closeDetail(); });
  });

  /** Server counts (GET /summary); used while every site is shown, otherwise the site's resources are counted here. */
  summary: ResourceSummary | null = null;
  private get serverCounts(): ResourceSummary | null { return this.siteScope.isAll() ? this.summary : null; }
  get total(): number { return this.serverCounts?.total ?? this.siteResources.length; }
  get activeCount(): number { return this.serverCounts?.active ?? this.siteResources.filter((r) => r.status === 'Active').length; }
  countAvail(a: Availability): number {
    const s = this.serverCounts;
    if (s) return a === 'On Leave' ? s.onLeave : a === 'On Job' ? s.onJob : a === 'In Maintenance' ? s.inMaintenance : (s.byAvailability?.[a] ?? 0);
    return this.siteResources.filter((r) => r.availability === a).length;
  }
  get open(): ResourceRecord | undefined { return this.resources.find((r) => r.code === this.openCode); }

  // ===== Filtering =====
  get filtered(): ResourceRecord[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.siteResources.filter((r) =>
      (!q || `${r.code} ${r.name} ${r.role} ${r.category} ${r.skills.join(' ')}`.toLowerCase().includes(q)) && (!this.fType || r.type === this.fType) &&
      (!this.fCategory || r.category === this.fCategory) && (!this.fAvail || r.availability === this.fAvail) && (!this.fLocation || r.location === this.fLocation) &&
      (!this.fStatus || r.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a[this.sortKey].localeCompare(b[this.sortKey]));
  }

  resetFilters(): void { this.search = this.fType = this.fCategory = this.fAvail = this.fLocation = this.fStatus = ''; }

  sortBy(key: 'code' | 'name'): void {
    if (this.sortKey === key) this.sortAsc = !this.sortAsc;
    else { this.sortKey = key; this.sortAsc = true; }
  }

  typeIcon(t: ResourceType) { return { Person: this.icons.User, Equipment: this.icons.Truck, Tool: this.icons.Wrench, Facility: this.icons.Settings }[t]; }
  availClass(a: Availability): string { return 'av--' + a.toLowerCase().replace(/ /g, '-'); }
  barClass(u: number): string { return u >= 90 ? 'bar--hot' : u >= 60 ? 'bar--ok' : 'bar--low'; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((r) => this.selected.has(r.code)); }
  toggleAll(on: boolean): void { this.filtered.forEach((r) => (on ? this.selected.add(r.code) : this.selected.delete(r.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  private syncDraft(): void { const o = this.open; this.draft = o ? { ...o, skills: [...o.skills] } : null; }

  view_(r: ResourceRecord, readOnly = false, scroll = true): void {
    const same = this.openCode === r.code;
    this.readOnly = readOnly;
    this.openCode = r.code;
    if (!same) this.tab = 'overview';
    this.newSkill = null;
    this.syncDraft();
    this.loadPlan(r);
    if (!same) {
      this.resetTabs();
      this.refresh(r);
    }
    this.loadTab();
    if (scroll) setTimeout(() => document.getElementById('res-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  /** Seven-day schedule and open job allocations of the open resource. */
  private loadPlan(r: ResourceRecord): void {
    if (!r.id) return;
    forkJoin({ schedule: this.api.schedule(r.id), allocations: this.api.allocations(r.id) }).subscribe({
      next: ({ schedule, allocations }) => {
        r.schedule = schedule.length ? schedule : r.schedule;
        r.allocations = allocations;
        if (this.draft && this.openCode === r.code) { this.draft.schedule = r.schedule; this.draft.allocations = allocations; }
      },
      error: (err) => this.fail(err, 'Could not load the schedule.'),
    });
    // Utilization & KPIs panel: this month so far (GET /api/resource-allocations/utilization).
    const now = new Date();
    this.api.utilization(r.id, new Date(now.getFullYear(), now.getMonth(), 1).toISOString(), now.toISOString()).subscribe({
      next: (rep) => {
        const u = rep.resources?.[0];
        if (!u) return;
        r.assignedHours = u.plannedHours;
        r.availableHours = u.availableHours;
        r.productiveHours = u.productiveHours;
        r.efficiency = u.efficiency ?? 0;
        if (this.draft && this.openCode === r.code) {
          Object.assign(this.draft, { assignedHours: r.assignedHours, availableHours: r.availableHours, productiveHours: r.productiveHours, efficiency: r.efficiency });
        }
      },
      error: (err) => this.fail(err, 'Could not load utilization.'),
    });
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

  /** Reloads the opened resource from the API (GET /{id}) so view / edit start from the stored copy. */
  private refresh(r: ResourceRecord): void {
    if (!r.id) return;
    this.api.get(r.id).subscribe({
      next: (fresh) => {
        const cur = this.resources.find((x) => x.id === fresh.id);
        if (!cur) return;
        // Keep the schedule / allocations / hours loaded by loadPlan.
        Object.assign(cur, { ...fresh, schedule: cur.schedule, allocations: cur.allocations, assignedHours: cur.assignedHours,
          availableHours: cur.availableHours, productiveHours: cur.productiveHours, efficiency: cur.efficiency });
        if (this.openCode === cur.code) this.syncDraft();
      },
      error: (err) => this.fail(err, 'Could not reload the resource.'),
    });
  }

  /** Active / Inactive (PATCH /{id}/status). */
  setStatus(status: 'Active' | 'Inactive'): void {
    const o = this.open;
    this.menu = '';
    if (!o?.id || this.busy || o.status === status) return;
    this.busy = true;
    this.api.setStatus(o.id, status).subscribe({
      next: (saved) => {
        this.busy = false;
        o.status = saved.status;
        if (this.draft) this.draft.status = saved.status;
        this.showToast(`${o.name} is now ${saved.status}.`);
        this.load(o.code);
      },
      error: (err) => this.fail(err, 'Could not change the status.'),
    });
  }

  /** POST /{id}/duplicate; opens the copy. */
  duplicateResource(): void {
    const o = this.open;
    if (!o?.id || this.busy) return;
    const name = prompt('Name for the copy:', `${o.name} (Copy)`);
    if (name === null) return;
    this.busy = true;
    this.api.duplicate(o.id, name.trim() || null).subscribe({
      next: (copy) => {
        this.busy = false;
        this.showToast(`${copy.name} created as ${copy.code}.`);
        this.load(copy.code);
      },
      error: (err) => this.fail(err, 'Could not duplicate the resource.'),
    });
  }

  /** POST /bulk-delete for the ticked rows. */
  bulkDelete(): void {
    const ids = this.resources.filter((r) => this.selected.has(r.code) && r.id).map((r) => r.id as string);
    if (!ids.length || this.busy || !confirm(`Delete ${ids.length} selected resource(s)?`)) return;
    this.busy = true;
    this.api.bulkDelete(ids).subscribe({
      next: (deleted) => {
        this.busy = false;
        this.selected.clear();
        this.showToast(`${deleted} resource(s) deleted.`);
        this.load(this.openCode && this.resources.some((r) => r.code === this.openCode && ids.includes(r.id ?? '')) ? null : this.openCode);
      },
      error: (err) => this.fail(err, 'Could not delete the selected resources.'),
    });
  }

  /** Soft-deletes the open resource (DELETE /api/resource-masters/{id}). */
  deleteResource(): void {
    const o = this.open;
    if (!o?.id || this.busy || !confirm(`Delete resource ${o.code} – ${o.name}?`)) return;
    this.busy = true;
    this.api.remove(o.id).subscribe({
      next: () => {
        this.busy = false;
        this.closeDetail();
        this.showToast(`${o.name} deleted.`);
        this.load(null);
      },
      error: (err) => this.fail(err, 'Could not delete the resource.'),
    });
  }

  private reportingToId(name: string): string | null {
    return this.options?.reportingTo.find((p) => p.resourceName === name)?.id ?? null;
  }

  private fail(err: unknown, fallback: string): void {
    this.busy = false;
    this.showToast(this.auth.errorMessage(err, fallback), true);
  }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d || this.busy) return;
    if (!d.name.trim()) return this.showToast('Enter a resource name.', true);
    this.busy = true;
    this.api.update({ ...d, id: o.id, name: d.name.trim() }, this.reportingToId(d.reportingTo)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.readOnly = true;
        this.showToast(`${saved.name} saved.`);
        this.load(saved.code);
      },
      error: (err) => this.fail(err, 'Could not save the resource.'),
    });
  }

  setAvailability(a: Availability): void {
    const o = this.open;
    this.menu = '';
    if (!o || this.busy) return;
    this.busy = true;
    this.api.setAvailability(o, a).subscribe({
      next: (saved) => {
        this.busy = false;
        o.availability = saved.availability;
        o.utilization = saved.utilization;
        if (this.draft) { this.draft.availability = saved.availability; this.draft.utilization = saved.utilization; }
        this.showToast(`${o.name} is now ${saved.availability}.`);
      },
      error: (err) => this.fail(err, 'Could not change availability.'),
    });
  }

  menu = '';

  // ===== Skills =====
  removeSkill(s: string): void { if (this.draft && !this.readOnly) this.draft.skills = this.draft.skills.filter((x) => x !== s); }

  addSkill(): void {
    const s = (this.newSkill ?? '').trim();
    if (s && this.draft && !this.draft.skills.includes(s)) this.draft.skills = [...this.draft.skills, s];
    this.newSkill = null;
  }

  // ===== Schedule =====
  get days(): { label: string; dow: string; state: DayState }[] {
    const d = this.draft ?? this.open;
    const [y, m, day] = SCHEDULE_START.split('-').map(Number);
    return (d?.schedule ?? []).map((state, i) => {
      const dt = new Date(y, m - 1, day + i);
      return { label: `${dt.getDate()} ${MON[dt.getMonth()]}`, dow: DAY[dt.getDay()], state };
    });
  }

  fmtDate(iso: string): string {
    if (!iso) return '—';
    const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
    return `${String(d).padStart(2, '0')}-${MON[m - 1]}-${y}`;
  }

  fmtStamp(s: string): string { return s ? `${this.fmtDate(s)} ${s.slice(11, 16)}`.trim() : '—'; }
  money(n: number): string { return `INR ${n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`; }
  dailyCost(r: ResourceRecord): number { return r.hourlyRate * 8; }
  allocationOf(r: ResourceRecord): Allocation[] { return r.allocations; }

  // ===== Add =====
  createOpen = false;
  addDraft: ResourceRecord = blank();
  showErrors = false;

  openAdd(type: ResourceType): void {
    this.addMenu = false;
    this.addDraft = { ...blank(), type, category: type === 'Person' ? 'Technician' : type === 'Equipment' ? 'Material Handling' : type === 'Tool' ? 'Inspection Tool' : 'Production' };
    this.showErrors = false;
    this.createOpen = true;
    this.nextCode = '';
    this.api.nextId().subscribe({ next: (id) => (this.nextCode = id), error: (err) => this.fail(err, 'Could not get the next resource ID.') });
  }

  /** ID the new resource will get (GET /next-id); the API assigns it on save. */
  nextCode = '';

  /** The API assigns the resource number. */
  createResource(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || !d.role.trim() || this.busy) return;
    this.busy = true;
    this.api.create({ ...d, name: d.name.trim(), role: d.role.trim(), skills: [] }, this.reportingToId(d.reportingTo)).subscribe({
      next: (created) => {
        this.busy = false;
        this.createOpen = false;
        this.resources = [...this.resources, created];
        this.view_(created);
        this.showToast(`${created.name} added as ${created.code}.`);
        this.load(created.code);
      },
      error: (err) => this.fail(err, 'Could not create the resource.'),
    });
  }

  // ===== Export =====
  /** Server CSV (GET /api/resource-masters/export) with the current filters. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    const f = { search: this.search.trim(), type: this.fType, category: this.fCategory, availability: this.fAvail, location: this.fLocation, status: this.fStatus };
    this.api.exportCsv(f).subscribe({
      next: (blob) => {
        this.busy = false;
        this.download(blob, `resources-${this.isoDay(0).replace(/-/g, '')}.csv`);
      },
      error: (err) => this.fail(err, 'Could not export resources.'),
    });
  }

  private download(blob: Blob, name: string): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = name;
    a.click();
    URL.revokeObjectURL(url);
  }

  // ===== Tabs: Assignments, Availability, Utilization =====
  jobAllocs: ResourceAllocationRow[] | null = null;
  conflicts: AllocationConflict[] = [];
  assetAllocs: AssetAllocation[] | null = null;
  activeAssetAlloc: AssetAllocation | null = null;
  assetResources: ResourceRecord[] = [];
  leaves: ResourceLeave[] | null = null;
  upcomingOnly = true;
  leaveDraft = { from: '', to: '', reason: 'Leave', reference: '' };
  util: ResourceUtilization | null = null;
  utilReport: UtilizationReport | null = null;
  utilFrom = this.isoDay(-7);
  utilTo = this.isoDay(0);

  private isoDay(offset: number): string {
    const d = new Date();
    d.setDate(d.getDate() + offset);
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  setTab(t: DetailTab): void {
    this.tab = t;
    this.loadTab();
  }

  private resetTabs(): void {
    this.jobAllocs = null;
    this.assetAllocs = null;
    this.leaves = null;
    this.conflicts = [];
    this.assetResources = [];
    this.activeAssetAlloc = null;
    this.util = null;
    this.utilReport = null;
  }

  /** Loads the open tab's data once per resource. */
  private loadTab(): void {
    if (!this.open?.id) return;
    if (this.tab === 'assignments' && this.jobAllocs === null) this.loadAssignments();
    if (this.tab === 'availability' && this.leaves === null) this.loadLeaves();
    if (this.tab === 'utilization' && this.utilReport === null) this.loadUtilization();
  }

  /** Job allocations + overlaps of this resource; for a resource standing for an asset, also the asset's allocations. */
  loadAssignments(): void {
    const o = this.open;
    if (!o?.id) return;
    const id = o.id;
    forkJoin({ rows: this.api.jobAllocations(id), conflicts: this.api.conflicts() }).subscribe({
      next: ({ rows, conflicts }) => {
        this.jobAllocs = rows;
        this.conflicts = conflicts.filter((c) => c.resourceId === id);
      },
      error: (err) => this.fail(err, 'Could not load allocations.'),
    });
    if (!o.assetId) return;
    forkJoin({ all: this.api.assetAllocations(o.assetId), active: this.api.activeAssetAllocations(o.assetId), linked: this.api.byAsset(o.assetId) }).subscribe({
      next: ({ all, active, linked }) => {
        this.assetAllocs = all;
        this.activeAssetAlloc = active[0] ?? null;
        this.assetResources = linked.filter((r) => r.code !== o.code);
      },
      error: (err) => this.fail(err, 'Could not load asset allocations.'),
    });
  }

  get assetResourceCodes(): string { return this.assetResources.map((r) => `${r.code} – ${r.name}`).join(', '); }

  allocOpen(a: ResourceAllocationRow): boolean { return a.status === 'Planned' || a.status === 'Active'; }

  /** Release (started) or cancel (not started) a job allocation. */
  endAllocation(a: ResourceAllocationRow, action: 'release' | 'cancel'): void {
    if (this.busy || !confirm(`${action === 'release' ? 'Release' : 'Cancel'} the allocation to ${a.jobOrderNo ?? 'this job'}?`)) return;
    this.busy = true;
    (action === 'release' ? this.api.releaseAllocation(a.id) : this.api.cancelAllocation(a.id)).subscribe({
      next: () => {
        this.busy = false;
        this.showToast(`Allocation ${action === 'release' ? 'released' : 'cancelled'}.`);
        this.afterAllocationChange();
      },
      error: (err) => this.fail(err, `Could not ${action} the allocation.`),
    });
  }

  private afterAllocationChange(): void {
    const o = this.open;
    if (!o) return;
    this.utilReport = null;
    this.loadAssignments();
    this.loadPlan(o);
  }

  // Assign to Job dialog (POST /api/resource-allocations)
  private readonly jobsApi = inject(JobOrdersApiService);
  jobs: ApiJobOrder[] = [];
  assignOpen = false;
  assign = { jobOrderId: '', stageNo: null as number | null, taskName: '', start: '', end: '', percent: 100, remarks: '', override: '' };
  /** Set after the API refused an overlapping window; the user may then give an override reason. */
  assignConflict = false;

  private loadJobs(): void {
    if (!this.jobs.length) this.jobsApi.list().subscribe({ next: (j) => (this.jobs = j), error: (err) => this.fail(err, 'Could not load job orders.') });
  }

  openAssign(): void {
    this.assign = { jobOrderId: '', stageNo: null, taskName: '', start: '', end: '', percent: 100, remarks: '', override: '' };
    this.assignConflict = false;
    this.showErrors = false;
    this.assignOpen = true;
    this.loadJobs();
  }

  saveAssign(): void {
    const o = this.open;
    const f = this.assign;
    this.showErrors = true;
    if (!o?.id || !f.jobOrderId || !f.start || !f.end || this.busy) return;
    this.busy = true;
    this.api
      .allocate({
        resourceMasterId: o.id,
        jobOrderId: f.jobOrderId,
        stageNo: f.stageNo ?? null,
        plannedStart: new Date(f.start).toISOString(),
        plannedEnd: new Date(f.end).toISOString(),
        substituteForId: null,
        substitutionReason: null,
        conflictOverrideReason: f.override.trim() || null,
        remarks: f.remarks.trim() || null,
        taskName: f.taskName.trim() || null,
        allocationPercent: Number(f.percent) || null,
      })
      .subscribe({
        next: (a) => {
          this.busy = false;
          this.assignOpen = false;
          this.showErrors = false;
          this.showToast(`${o.name} allocated to ${a.jobOrderNo ?? 'the job'}.`);
          this.afterAllocationChange();
        },
        error: (err: { status?: number; error?: { conflicts?: unknown } }) => {
          // 409 with conflicts: the window overlaps another allocation; an override reason lets it through.
          if (err?.status === 409 && err.error?.conflicts) this.assignConflict = true;
          this.fail(err, 'Could not allocate the resource.');
        },
      });
  }

  // Record actual usage dialog (PATCH /api/resource-allocations/{id}/actual)
  actualFor: ResourceAllocationRow | null = null;
  actual = { start: '', end: '', productive: null as number | null, idle: null as number | null, remarks: '' };

  openActual(a: ResourceAllocationRow): void {
    this.actualFor = a;
    this.actual = { start: this.localInput(a.actualStart), end: this.localInput(a.actualEnd), productive: a.productiveHours, idle: a.idleHours, remarks: a.remarks ?? '' };
  }

  saveActual(): void {
    const a = this.actualFor;
    const f = this.actual;
    if (!a || this.busy) return;
    this.busy = true;
    this.api
      .recordActual(a.id, {
        actualStart: f.start ? new Date(f.start).toISOString() : null,
        actualEnd: f.end ? new Date(f.end).toISOString() : null,
        productiveHours: f.productive ?? null,
        idleHours: f.idle ?? null,
        remarks: f.remarks.trim() || null,
      })
      .subscribe({
        next: () => {
          this.busy = false;
          this.actualFor = null;
          this.showToast('Actual usage recorded.');
          this.afterAllocationChange();
        },
        error: (err) => this.fail(err, 'Could not record actual usage.'),
      });
  }

  /** ISO timestamp → value of a datetime-local input. */
  private localInput(iso: string | null): string {
    if (!iso) return '';
    const d = new Date(iso);
    const p = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
  }

  // Asset allocation dialog (/api/wip-allocations): new, edit or release
  assetMode: '' | 'new' | 'edit' | 'release' = '';
  assetFor: AssetAllocation | null = null;
  assetForm = { jobId: '', projectId: '', workOrderRef: '', purpose: '', from: '', to: '', remarks: '' };

  openAssetNew(): void {
    this.assetFor = null;
    this.assetForm = { jobId: '', projectId: '', workOrderRef: '', purpose: '', from: '', to: '', remarks: '' };
    this.showErrors = false;
    this.assetMode = 'new';
    this.loadJobs();
  }

  /** Edit / release start from the allocation as stored now (GET /api/wip-allocations/{id}). */
  openAsset(a: AssetAllocation, mode: 'edit' | 'release'): void {
    if (this.busy) return;
    this.api.assetAllocation(a.id).subscribe({
      next: (x) => {
        this.assetFor = x;
        this.assetForm = {
          jobId: x.jobId ?? '', projectId: x.projectId ?? '', workOrderRef: x.workOrderRef ?? '', purpose: x.purpose ?? '',
          from: this.localInput(x.allocatedFrom), to: this.localInput(x.allocatedTo), remarks: '',
        };
        this.showErrors = false;
        this.assetMode = mode;
      },
      error: (err) => this.fail(err, 'Could not load the allocation.'),
    });
  }

  saveAsset(): void {
    const o = this.open;
    const f = this.assetForm;
    const mode = this.assetMode;
    const iso = (v: string) => (v ? new Date(v).toISOString() : null);
    if (!o?.assetId || !mode || this.busy) return;
    this.showErrors = true;
    if (mode === 'new' && !f.jobId.trim() && !f.projectId.trim()) return;
    const call =
      mode === 'new'
        ? this.api.createAssetAllocation({
            assetId: o.assetId, assetName: o.assetName || null, jobId: f.jobId.trim() || null, projectId: f.projectId.trim() || null,
            workOrderRef: f.workOrderRef.trim() || null, purpose: f.purpose.trim() || null, allocatedFrom: iso(f.from), allocatedTo: iso(f.to), clientId: null,
          })
        : mode === 'edit'
          ? this.api.updateAssetAllocation(this.assetFor!.id, { allocatedFrom: iso(f.from), allocatedTo: iso(f.to), purpose: f.purpose.trim() || null, workOrderRef: f.workOrderRef.trim() || null })
          : this.api.releaseAssetAllocation(this.assetFor!.id, f.remarks.trim() || null);
    this.busy = true;
    call.subscribe({
      next: () => {
        this.busy = false;
        this.assetMode = '';
        this.showErrors = false;
        this.showToast(mode === 'new' ? 'Asset allocated.' : mode === 'edit' ? 'Allocation updated.' : 'Asset released.');
        this.loadAssignments();
      },
      error: (err) => this.fail(err, 'Could not save the asset allocation.'),
    });
  }

  // Leave / maintenance blocks (/api/resource-masters/{id}/leaves)
  loadLeaves(): void {
    const o = this.open;
    if (!o?.id) return;
    this.api.leaves(o.id, this.upcomingOnly).subscribe({ next: (rows) => (this.leaves = rows), error: (err) => this.fail(err, 'Could not load leave.') });
  }

  addLeave(): void {
    const o = this.open;
    const f = this.leaveDraft;
    this.showErrors = true;
    if (!o?.id || !f.from || !f.to || this.busy) return;
    this.busy = true;
    this.api.addLeave(o.id, { from: f.from, to: f.to, reason: f.reason, reference: f.reference.trim() || null }).subscribe({
      next: (r) => {
        this.busy = false;
        this.showErrors = false;
        this.leaveDraft = { from: '', to: '', reason: 'Leave', reference: '' };
        this.showToast(r.warning ?? `${r.reason ?? 'Leave'} added.`, !!r.warning);
        this.loadLeaves();
        this.loadPlan(o);
      },
      error: (err) => this.fail(err, 'Could not add the leave.'),
    });
  }

  removeLeave(l: ResourceLeave): void {
    const o = this.open;
    if (!o?.id || this.busy || !confirm(`Remove ${l.reason ?? 'leave'} ${this.fmtDate(l.from)} – ${this.fmtDate(l.to)}?`)) return;
    this.busy = true;
    this.api.removeLeave(o.id, l.id).subscribe({
      next: () => {
        this.busy = false;
        this.showToast('Removed.');
        this.loadLeaves();
        this.loadPlan(o);
      },
      error: (err) => this.fail(err, 'Could not remove the leave.'),
    });
  }

  // Utilization (GET /api/resource-allocations/utilization)
  loadUtilization(): void {
    const o = this.open;
    if (!o?.id || !this.utilFrom || !this.utilTo) return;
    const [fy, fm, fd] = this.utilFrom.split('-').map(Number);
    const [ty, tm, td] = this.utilTo.split('-').map(Number);
    this.api.utilization(o.id, new Date(fy, fm - 1, fd).toISOString(), new Date(ty, tm - 1, td + 1).toISOString()).subscribe({
      next: (rep) => {
        this.utilReport = rep;
        this.util = rep.resources?.[0] ?? null;
      },
      error: (err) => this.fail(err, 'Could not load utilization.'),
    });
  }

  @HostListener('document:click')
  onDocClick(): void { this.addMenu = false; this.menu = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = this.assignOpen = false; this.actualFor = null; this.assetMode = ''; this.addMenu = false; this.menu = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
