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
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { Allocation, Availability, DayState, ResourceRecord, ResourceType } from './resource.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'overview' | 'assignments' | 'skills' | 'availability' | 'utilization' | 'cost' | 'documents' | 'history';

/** First day of the schedule strip (static demo). */
const SCHEDULE_START = rd('2026-11-10');
const DAY = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

const make = (r: Partial<ResourceRecord> & Pick<ResourceRecord, 'code' | 'name' | 'type' | 'category' | 'role' | 'location' | 'availability' | 'utilization'>): ResourceRecord => ({
  department: 'Operations', reportingTo: 'Rohan Desai', contact: '+971 50 123 4567', email: '', status: 'Active', skills: [], certifications: [],
  schedule: ['Available', 'Available', 'Available', 'Available', 'Available', 'Available', 'Available'], allocations: [], assignedHours: 0, availableHours: 160,
  productiveHours: 0, efficiency: 0, costType: 'Internal', hourlyRate: 0, overtimeRate: 0, costCenter: 'OPS-01', ...r,
});

/** Static demo data until the resource API is wired up. */
const RESOURCES: ResourceRecord[] = mockOnly(() => [
  make({
    code: 'RES-001', name: 'Aarav Mehta', type: 'Person', category: 'Technician', role: 'Maintenance Technician', location: 'Riverside Plant - Zone A', availability: 'Available', utilization: 68,
    email: 'aarav.mehta@example.com', skills: ['Electrical Maintenance', 'Mechanical Fitter', 'PLC Basics', 'Work at Height', 'LOTO', 'Forklift (Certified)'],
    certifications: [
      { name: 'Electrical Work Permit', number: 'EWP-7742', validUntil: '2028-09-15', status: 'Valid' },
      { name: 'LOTO Certification', number: 'LOTO-3381', validUntil: '2028-08-20', status: 'Valid' },
      { name: 'Forklift Operator', number: 'FL-9921', validUntil: '2028-06-10', status: 'Valid' },
    ],
    schedule: ['Available', 'Available', 'Assigned', 'Assigned', 'On Leave', 'On Leave', 'Available'],
    allocations: [{ job: 'JO-000784', task: 'Changeover – Line 1', start: rd('2026-11-10T08:00'), end: rd('2026-11-10T16:00'), allocation: 100 }],
    assignedHours: 108, availableHours: 160, productiveHours: 106, efficiency: 98, hourlyRate: 75, overtimeRate: 112.5,
  }),
  make({
    code: 'RES-002', name: 'Forklift-01', type: 'Equipment', category: 'Material Handling', role: 'Forklift Operator', location: 'Warehouse', availability: 'On Job', utilization: 92, email: '',
    skills: ['Load Handling'], assignedHours: 147, availableHours: 160, productiveHours: 140, efficiency: 95, hourlyRate: 40, overtimeRate: 60, costCenter: 'LOG-02', department: 'Logistics',
    allocations: [{ job: 'JO-000771', task: 'Pallet Movement', start: rd('2026-11-10T07:00'), end: rd('2026-11-10T15:00'), allocation: 100 }],
  }),
  make({ code: 'RES-003', name: 'Calibration Kit', type: 'Tool', category: 'Inspection Tool', role: 'Calibration', location: 'QC Lab', availability: 'Available', utilization: 35, department: 'Quality', assignedHours: 56, productiveHours: 52, efficiency: 93, hourlyRate: 15, overtimeRate: 22.5, costCenter: 'QC-01' }),
  make({
    code: 'RES-004', name: 'Assembly Line-02', type: 'Facility', category: 'Production', role: 'Assembly', location: 'Production Hall', availability: 'In Use', utilization: 100, department: 'Production',
    assignedHours: 160, productiveHours: 148, efficiency: 92, hourlyRate: 220, overtimeRate: 330, costCenter: 'PRD-01',
  }),
  make({
    code: 'RES-005', name: 'Kabir Shah', type: 'Person', category: 'Supervisor', role: 'Operations Supervisor', location: 'Riverside Plant - Zone B', availability: 'On Leave', utilization: 0, email: 'kabir.shah@example.com',
    skills: ['Shift Planning', 'Safety Lead'], schedule: ['On Leave', 'On Leave', 'On Leave', 'On Leave', 'On Leave', 'Available', 'Available'], hourlyRate: 95, overtimeRate: 142.5,
  }),
], []);

function blank(): ResourceRecord {
  return make({ code: '', name: '', type: 'Person', category: 'Technician', role: '', location: 'Riverside Plant - Zone A', availability: 'Available', utilization: 0 });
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
  readonly categories = ['Technician', 'Supervisor', 'Material Handling', 'Inspection Tool', 'Production'];
  readonly availabilities: Availability[] = ['Available', 'On Job', 'In Use', 'On Leave', 'In Maintenance'];
  readonly departments = ['Operations', 'Logistics', 'Quality', 'Production', 'Maintenance'];
  readonly locations = ['Riverside Plant - Zone A', 'Riverside Plant - Zone B', 'Warehouse', 'QC Lab', 'Production Hall'];
  readonly people = ['Rohan Desai', 'Vikram Joshi', 'Ananya Rao'];

  resources: ResourceRecord[] = RESOURCES;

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

  view_(r: ResourceRecord, readOnly = false): void {
    this.readOnly = readOnly;
    this.openCode = r.code;
    this.tab = 'overview';
    this.newSkill = null;
    this.syncDraft();
    setTimeout(() => document.getElementById('res-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter a resource name.', true);
    Object.assign(o, d, { name: d.name.trim() });
    this.readOnly = true;
    this.showToast(`${o.name} saved.`);
  }

  setAvailability(a: Availability): void {
    const o = this.open;
    if (!o) return;
    o.availability = a;
    if (this.draft) this.draft.availability = a;
    this.menu = '';
    this.showToast(`${o.name} is now ${a}.`);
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
    const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
    return `${String(d).padStart(2, '0')}-${MON[m - 1]}-${y}`;
  }

  fmtStamp(s: string): string { return `${this.fmtDate(s)} ${s.slice(11, 16)}`; }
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

  private nextCode(): string {
    const n = Math.max(0, ...this.resources.map((r) => Number(r.code.replace(/\D/g, '')) || 0)) + 1;
    return `RES-${String(n).padStart(3, '0')}`;
  }

  createResource(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || !d.role.trim()) return;
    const created: ResourceRecord = { ...d, name: d.name.trim(), role: d.role.trim(), code: this.nextCode(), skills: [] };
    this.resources = [...this.resources, created];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.name} added as ${created.code}.`);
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
