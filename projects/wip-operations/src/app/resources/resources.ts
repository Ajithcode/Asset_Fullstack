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
} from 'lucide-angular';
import { forkJoin } from 'rxjs';
import { AuthService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Allocation, Availability, DayState, ResourceRecord, ResourceType } from './resource.model';
import { ResourceOptions, ResourcesApiService } from './resources-api.service';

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
    LayoutGrid, List, Mail, MapPin, Pencil, Phone, Plus, RotateCcw, Search, Settings, Truck, User, UserCheck, Users, Wrench, X,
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
    forkJoin({ list: this.api.list(), options: this.api.options() }).subscribe({
      next: ({ list, options }) => {
        this.resources = list;
        this.options = options;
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

  get total(): number { return this.siteResources.length; }
  get activeCount(): number { return this.siteResources.filter((r) => r.status === 'Active').length; }
  countAvail(a: Availability): number { return this.siteResources.filter((r) => r.availability === a).length; }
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
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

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
  }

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
  exportCsv(): void {
    const head = ['ID', 'Name', 'Type', 'Category', 'Role / Skill', 'Location', 'Availability', 'Utilization %', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((r) => [r.code, r.name, r.type, r.category, r.role, r.location, r.availability, r.utilization, r.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'resources.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:click')
  onDocClick(): void { this.addMenu = false; this.menu = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; this.addMenu = false; this.menu = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
