import { Component, HostListener, OnDestroy } from '@angular/core';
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
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'general' | 'rules' | 'applicability' | 'escalation' | 'performance' | 'history';

/** Today for the demo, so "expiring in 30 days" is stable. */
const TODAY = rd('2026-11-25');

const rules = (resp: number, ack: number, res: number, close: number, hours = '24 x 7'): SlaRule[] => [
  { stage: 'Response Time', targetMin: resp, measureFrom: 'Ticket Creation', businessHours: hours },
  { stage: 'Acknowledgement', targetMin: ack, measureFrom: 'Ticket Creation', businessHours: hours },
  { stage: 'Resolution Time', targetMin: res, measureFrom: 'Response Time', businessHours: hours },
  { stage: 'Closure Time', targetMin: close, measureFrom: 'Resolution Time', businessHours: hours },
];

const esc = (a: number, b: number, c: number, ...to: string[]): SlaEscalation[] =>
  [a, b, c].map((afterMin, i) => ({ level: i + 1, afterMin, escalateTo: to[i], email: true, push: true }));

const sla = (r: Partial<SlaRecord> & Pick<SlaRecord, 'code' | 'name' | 'type' | 'applicableTo' | 'priority' | 'responseMin' | 'resolutionMin' | 'compliance'>): SlaRecord => ({
  category: 'General', status: 'Active', owner: 'Maintenance', description: '', validUntil: '2027-06-30', rules: rules(r.responseMin, 10, r.resolutionMin, 15), assetTypes: [], locations: ['Riverside Plant'],
  departments: ['Maintenance'], applicableFor: [], escalations: esc(15, 30, 60, 'Team Lead', 'Maintenance Manager', 'Operations Head'), totalTickets: 0, breached: 0, avgResponseMin: 0, avgResolutionMin: 0, ...r,
});

/** Static demo data until the SLA API is wired up. */
const SLAS: SlaRecord[] = mockOnly(() => [
  sla({
    code: 'SLA-MNT-001', name: 'Preventive Maintenance SLA', type: 'Maintenance', category: 'Preventive', applicableTo: 'All Equipment', priority: 'High', responseMin: 30, resolutionMin: 240, compliance: 98.6,
    description: 'Planned maintenance completed inside the scheduled window.', assetTypes: ['Generator', 'Chiller', 'HVAC'], applicableFor: ['Preventive'], totalTickets: 212, breached: 3, avgResponseMin: 18, avgResolutionMin: 205, validUntil: rd('2026-12-15'),
  }),
  sla({
    code: 'SLA-BKD-002', name: 'Breakdown Response SLA', type: 'Maintenance', category: 'Breakdown / Corrective', applicableTo: 'Critical Assets', priority: 'Critical', responseMin: 15, resolutionMin: 120, compliance: 96.4,
    description: 'SLA for breakdown incidents to ensure rapid response and restoration of asset availability.', assetTypes: ['Generator', 'Chiller', 'HVAC'], locations: ['Riverside Plant', 'Utilities Block'],
    applicableFor: ['Breakdown (Unplanned)'], rules: rules(15, 10, 120, 15), totalTickets: 147, breached: 5, avgResponseMin: 11, avgResolutionMin: 106,
  }),
  sla({
    code: 'SLA-INSP-003', name: 'Inspection Completion SLA', type: 'Inspection', category: 'Regulatory', applicableTo: 'Regulatory Assets', priority: 'Medium', responseMin: 60, resolutionMin: 480, compliance: 94.8,
    owner: 'Quality', departments: ['Quality'], assetTypes: ['Pressure Vessel', 'Boiler'], applicableFor: ['Inspection'], rules: rules(60, 30, 480, 30, '8 x 5'), totalTickets: 96, breached: 5, avgResponseMin: 44, avgResolutionMin: 410, validUntil: rd('2026-12-10'),
  }),
  sla({
    code: 'SLA-OPS-004', name: 'Work Order Execution SLA', type: 'Operations', category: 'Execution', applicableTo: 'Production Lines', priority: 'High', responseMin: 30, resolutionMin: 360, compliance: 95.1,
    owner: 'Production', departments: ['Production'], assetTypes: ['Conveyor', 'CNC'], applicableFor: ['Breakdown (Unplanned)', 'Preventive'], totalTickets: 188, breached: 9, avgResponseMin: 24, avgResolutionMin: 322, validUntil: rd('2026-12-20'),
  }),
  sla({
    code: 'SLA-SRV-005', name: 'Service Request SLA', type: 'Service Request', category: 'Service', applicableTo: 'All Assets', priority: 'Medium', responseMin: 60, resolutionMin: 480, compliance: 97.2,
    owner: 'Facilities', departments: ['Facilities'], totalTickets: 74, breached: 2, avgResponseMin: 38, avgResolutionMin: 395,
  }),
], []);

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
  readonly icons = {
    Bell, Box, ChartColumn, Check, CircleAlert, CircleCheck, CircleX, ClipboardList, Clock, Copy, Download, Eye, FileText, Flag, Headset, LayoutGrid, List, Mail, Network, Pencil,
    Plus, Power, RotateCcw, Search, Settings, SquareCheck, Timer, Trash2, Wrench, X,
  };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'general', label: 'General' }, { key: 'rules', label: 'SLA Rules & Targets' }, { key: 'applicability', label: 'Applicability' },
    { key: 'escalation', label: 'Escalation & Notifications' }, { key: 'performance', label: 'Performance & Compliance' }, { key: 'history', label: 'Review & History' },
  ];
  readonly types: SlaType[] = ['Maintenance', 'Inspection', 'Operations', 'Service Request'];
  readonly priorities: SlaPriority[] = ['Low', 'Medium', 'High', 'Critical'];
  readonly assetTypeOptions = ['Generator', 'Chiller', 'HVAC', 'Conveyor', 'CNC', 'Boiler', 'Pressure Vessel'];
  readonly locationOptions = ['Riverside Plant', 'Utilities Block', 'Warehouse', 'Production Hall'];
  readonly departments = ['Maintenance', 'Quality', 'Production', 'Facilities', 'Logistics'];
  readonly categories = ['Preventive', 'Breakdown / Corrective', 'Regulatory', 'Execution', 'Service', 'General'];
  readonly appliesTo = ['All Equipment', 'All Assets', 'Critical Assets', 'Regulatory Assets', 'Production Lines'];
  readonly applicableOptions: ApplicableFor[] = ['Breakdown (Unplanned)', 'Preventive', 'Inspection'];
  readonly escalateToOptions = ['Team Lead', 'Maintenance Manager', 'Operations Head', 'Plant Manager'];
  readonly measureOptions = ['Ticket Creation', 'Response Time', 'Resolution Time'];
  readonly hourOptions = ['24 x 7', '16 x 6', '8 x 5'];
  readonly ringLen = 2 * Math.PI * 52;

  slas: SlaRecord[] = SLAS;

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

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Counts =====
  get total(): number { return this.slas.length; }
  get activeCount(): number { return this.slas.filter((s) => s.status === 'Active').length; }
  get expiring(): number {
    const [y, m, d] = TODAY.split('-').map(Number);
    const limit = new Date(y, m - 1, d + 30).getTime();
    const now = new Date(y, m - 1, d).getTime();
    return this.slas.filter((s) => {
      const [yy, mm, dd] = s.validUntil.split('-').map(Number);
      const t = new Date(yy, mm - 1, dd).getTime();
      return t >= now && t <= limit;
    }).length;
  }
  get breachedCount(): number { return this.slas.filter((s) => s.breached > 0).length; }
  get overall(): number {
    const t = this.slas.reduce((n, s) => n + s.totalTickets, 0);
    const b = this.slas.reduce((n, s) => n + s.breached, 0);
    return t ? Math.round(((t - b) / t) * 1000) / 10 : 0;
  }
  get open(): SlaRecord | undefined { return this.slas.find((s) => s.code === this.openCode); }

  // ===== Filtering =====
  get assetFilterOptions(): string[] { return [...new Set(this.slas.flatMap((s) => s.assetTypes))]; }
  get filtered(): SlaRecord[] {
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
    setTimeout(() => document.getElementById('sla-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }
  get descLength(): number { return this.draft?.description.length ?? 0; }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter an SLA name.', true);
    Object.assign(o, this.clone_(d), { name: d.name.trim() });
    this.readOnly = true;
    this.showToast(`${o.name} saved.`);
  }

  duplicate(s: SlaRecord): void {
    const copy: SlaRecord = { ...this.clone_(s), code: this.nextCode(s.type), name: `${s.name} (Copy)`, status: 'Inactive', compliance: 0, totalTickets: 0, breached: 0, avgResponseMin: 0, avgResolutionMin: 0 };
    this.slas = [...this.slas, copy];
    this.view_(copy);
    this.showToast(`Cloned as ${copy.code}.`);
  }

  toggleActive(s: SlaRecord): void {
    s.status = s.status === 'Active' ? 'Inactive' : 'Active';
    if (this.draft && this.draft.code === s.code) this.draft.status = s.status;
    this.showToast(`${s.name} ${s.status === 'Active' ? 'activated' : 'deactivated'}.`);
  }

  remove(s: SlaRecord): void {
    this.slas = this.slas.filter((x) => x.code !== s.code);
    this.selected.delete(s.code);
    if (this.openCode === s.code) this.closeDetail();
    this.showToast(`${s.name} deleted.`);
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

  private nextCode(type: SlaType): string {
    const p = { Maintenance: 'MNT', Inspection: 'INSP', Operations: 'OPS', 'Service Request': 'SRV' }[type];
    const n = Math.max(0, ...this.slas.map((s) => Number(s.code.split('-')[2]) || 0)) + 1;
    return `SLA-${p}-${String(n).padStart(3, '0')}`;
  }

  createSla(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || !(Number(d.responseMin) > 0) || !(Number(d.resolutionMin) > 0)) return;
    const created: SlaRecord = { ...d, name: d.name.trim(), code: this.nextCode(d.type), rules: rules(Number(d.responseMin), 10, Number(d.resolutionMin), 15) };
    this.slas = [...this.slas, created];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.name} created as ${created.code}.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Code', 'Name', 'Type', 'Applicable To', 'Priority', 'Response', 'Resolution', 'Compliance %', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((s) => [s.code, s.name, s.type, s.applicableTo, s.priority, this.fmtMin(s.responseMin), this.fmtMin(s.resolutionMin), s.compliance, s.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'slas.csv';
    a.click();
    URL.revokeObjectURL(url);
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
