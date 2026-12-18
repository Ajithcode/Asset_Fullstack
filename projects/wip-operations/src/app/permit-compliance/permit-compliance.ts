import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Building2,
  Calendar,
  CalendarClock,
  Check,
  ClipboardCheck,
  Copy,
  Download,
  Eye,
  FileText,
  Flame,
  Hammer,
  LayoutGrid,
  Link,
  List,
  MapPin,
  Pencil,
  Plus,
  Printer,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Upload,
  User,
  X,
  Zap,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Permit, PermitStatus } from './permit.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'details' | 'checklist' | 'approvals' | 'linked' | 'documents' | 'activity';

const TYPES = ['Hot Work Permit', 'Work at Height', 'Confined Space', 'Electrical Permit', 'Lifting Permit'];
const CATEGORIES = ['Health & Safety', 'HSE / Site Safety', 'Regulatory', 'Safety / LOTO', 'Operations / HSE'];
const LOCATIONS = ['Production Line A', 'Roof – Zone B', 'Utility Area', 'Riverside Plant', 'Yard – Zone B'];
const OWNERS = ['Aarav Mehta', 'Neha Kulkarni', 'Vikram Joshi', 'Meera Iyer'];

const CHECKS = [
  'Risk assessment (JSA) attached', 'Fire watch arrangement', 'Gas test (LEL) within limits', 'Work area barricaded / signages',
  'Emergency equipment available', 'Competent & authorized personnel', 'PPE (welding, eye, hand, body) available', 'Final area inspection & clearance',
];

function permit(p: Pick<Permit, 'id' | 'title' | 'type' | 'category' | 'job' | 'jobTitle' | 'location' | 'validFrom' | 'validTo' | 'status'> & { done: number } & Partial<Permit>): Permit {
  const { done, ...rest } = p;
  return {
    owner: 'Aarav Mehta', description: `${p.title} as part of ${p.jobTitle.toLowerCase()}.`, maxDuration: '10 Hours', area: p.location,
    conditions: ['Continuous fire watch during work', 'No flammable material within 5 m', 'Gas test before and after work'],
    checklist: CHECKS.map((item, i) => ({ item, done: i < done })),
    approvals: [
      { step: 'Requested by', by: 'Aarav Mehta', at: p.validFrom.slice(0, 10) + 'T08:15', done: true },
      { step: 'Reviewed (HSE)', by: 'Neha Kulkarni', at: p.validFrom.slice(0, 10) + 'T09:00', done: true },
      { step: 'Approved (Operations)', by: 'Vikram Joshi', at: p.validFrom.slice(0, 10) + 'T09:40', done: done > 0 },
      { step: 'Issued', by: 'System', at: p.validFrom.slice(0, 10) + 'T10:00', done: p.status === 'Active' || p.status === 'Closed' },
    ],
    assets: [{ code: 'CONV-001', name: 'Main Conveyor' }, { code: 'WLD-001', name: 'Welding Machine' }],
    docs: [{ name: 'JSA – Hot Work.pdf', size: '1.2 MB' }, { name: 'Gas Test Report.pdf', size: '560 KB' }, { name: 'Risk Assessment.pdf', size: '980 KB' }],
    activity: [
      { at: p.validFrom.slice(0, 10) + 'T10:00', by: 'System', text: 'Permit issued.' },
      { at: p.validFrom.slice(0, 10) + 'T09:40', by: 'Vikram Joshi', text: 'Approved by Operations.' },
      { at: p.validFrom.slice(0, 10) + 'T08:15', by: 'Aarav Mehta', text: 'Permit requested.' },
    ],
    ...rest,
  };
}

/** Demo permits, kept in memory until the permit API is wired up. */
const PERMITS: Permit[] = mockOnly(() => [
  permit({ id: 'PRM-2026-0145', title: 'Hot Work – Pipe Welding', type: 'Hot Work Permit', category: 'Health & Safety', job: 'JO-000784', jobTitle: 'Conveyor Changeover', location: 'Production Line A', validFrom: rd('2026-11-17T08:00'), validTo: rd('2026-11-17T18:00'), status: 'Active', done: 8 }),
  permit({ id: 'PRM-2026-0144', title: 'Work at Height – HVAC', type: 'Work at Height', category: 'HSE / Site Safety', job: 'JO-000783', jobTitle: 'HVAC Filter Replacement', location: 'Roof – Zone B', validFrom: rd('2026-11-16T08:00'), validTo: rd('2026-11-20T18:00'), status: 'Active', owner: 'Meera Iyer', done: 8, maxDuration: '10 Hours', conditions: ['Full-body harness anchored at all times', 'No work in wind above 30 km/h', 'Rescue plan in place'], assets: [{ code: 'HVAC-00231', name: 'Rooftop HVAC Unit' }], docs: [{ name: 'Height Work Plan.pdf', size: '740 KB' }] }),
  permit({ id: 'PRM-2026-0143', title: 'Confined Space – Tank Cleaning', type: 'Confined Space', category: 'Regulatory', job: 'JO-000782', jobTitle: 'Tank Cleaning', location: 'Utility Area', validFrom: rd('2026-11-15T07:00'), validTo: rd('2026-11-15T17:00'), status: 'In Progress', owner: 'Vikram Joshi', done: 6, conditions: ['Attendant stationed at entry', 'Continuous atmospheric monitoring', 'Rescue equipment on standby'], assets: [{ code: 'TNK-00045', name: 'Storage Tank 45' }] }),
  permit({ id: 'PRM-2026-0142', title: 'Electrical Isolation (LOTO)', type: 'Electrical Permit', category: 'Safety / LOTO', job: 'JO-000781', jobTitle: 'Electrical Isolation', location: 'Riverside Plant', validFrom: rd('2026-11-14T08:00'), validTo: rd('2026-11-14T16:00'), status: 'Closed', owner: 'Neha Kulkarni', done: 8, conditions: ['Lock and tag on all sources', 'Zero-energy verified before start', 'Only authorized electricians'], assets: [{ code: 'SWG-00012', name: 'Main Switchgear' }] }),
  permit({ id: 'PRM-2026-0141', title: 'Crane Lifting Operation', type: 'Lifting Permit', category: 'Operations / HSE', job: 'JO-000780', jobTitle: 'Equipment Lift', location: 'Yard – Zone B', validFrom: rd('2026-11-14T08:00'), validTo: rd('2026-11-16T18:00'), status: 'Active', owner: 'Meera Iyer', done: 8, conditions: ['Lift plan approved', 'Exclusion zone barricaded', 'Certified rigger and signaller'], assets: [{ code: 'CRN-00007', name: 'Mobile Crane' }] }),
], []);

@Component({
  selector: 'app-permit-compliance',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './permit-compliance.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './permit-compliance.css', '../shared/wip-purple-theme.css'],
})
export class PermitCompliance implements OnDestroy {
  readonly icons = {
    Building2, Calendar, CalendarClock, Check, ClipboardCheck, Copy, Download, Eye, FileText, Flame, Hammer, LayoutGrid, Link, List, MapPin, Pencil, Plus, Printer,
    RotateCcw, Search, Settings, ShieldCheck, Upload, User, X, Zap,
  };

  readonly types = TYPES;
  readonly categories = CATEGORIES;
  readonly locations = LOCATIONS;
  readonly owners = OWNERS;
  readonly statuses: PermitStatus[] = ['Active', 'In Progress', 'Expiring Soon', 'Expired', 'Closed', 'Draft'];
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Details' }, { key: 'checklist', label: 'Checklist & Compliance' }, { key: 'approvals', label: 'Approvals & Workflow' },
    { key: 'linked', label: 'Linked Jobs & Assets' }, { key: 'documents', label: 'Documents' }, { key: 'activity', label: 'Activity & History' },
  ];

  permits: Permit[] = PERMITS;

  search = '';
  fType = '';
  fCategory = '';
  fLocation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: DetailTab = 'details';
  editing = false;
  draft: Permit | null = null;

  dialogOpen = false;
  showErrors = false;
  form = this.blankForm();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Filtering =====

  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get sitePermits(): Permit[] {
    return this.permits.filter((p) => (!siteIdOf(p.location) || this.siteScope.matches(p.location)) && this.dateScope.matches(p.validFrom));
  }
  /** Date range chosen in the header: permits issued (valid from) in it. */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open permit that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openId && !this.sitePermits.some((p) => p.id === this.openId)) this.closeDetail(); });
  });

  get filtered(): Permit[] {
    const q = this.search.trim().toLowerCase();
    return this.sitePermits.filter(
      (p) =>
        (!this.fType || p.type === this.fType) && (!this.fCategory || p.category === this.fCategory) && (!this.fLocation || p.location === this.fLocation) &&
        (!this.fStatus || p.status === this.fStatus) && (!q || `${p.id} ${p.title} ${p.job} ${p.location}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void {
    this.search = this.fType = this.fCategory = this.fLocation = this.fStatus = '';
  }

  get total(): number { return this.sitePermits.length; }
  countOf(s: PermitStatus): number { return this.sitePermits.filter((p) => p.status === s).length; }
  /** Active permits, counting those in progress. */
  get activeCount(): number { return this.sitePermits.filter((p) => p.status === 'Active' || p.status === 'In Progress').length; }
  get expiringCount(): number { return this.sitePermits.filter((p) => p.status === 'Expiring Soon').length; }
  get compliance(): number {
    const all = this.sitePermits.flatMap((p) => p.checklist);
    return all.length ? Math.round((all.filter((c) => c.done).length / all.length) * 100) : 0;
  }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((p) => this.selected.has(p.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((p) => (on ? this.selected.add(p.id) : this.selected.delete(p.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Per-permit figures =====

  pct(p: Permit): number { return p.checklist.length ? Math.round((p.checklist.filter((c) => c.done).length / p.checklist.length) * 100) : 0; }
  doneCount(p: Permit): number { return p.checklist.filter((c) => c.done).length; }
  approvalsDone(p: Permit): number { return p.approvals.filter((a) => a.done).length; }
  docsRequiredMet(p: Permit): number { return Math.min(p.docs.length, 3); }
  compliant(p: Permit): boolean { return this.pct(p) === 100 && p.docs.length >= 3; }
  pctClass(n: number): string { return n >= 100 ? 'bar--done' : n >= 60 ? 'bar--mid' : 'bar--low'; }

  get open(): Permit | null { return this.permits.find((p) => p.id === this.openId) ?? null; }

  // ===== Display helpers =====

  statusClass(s: PermitStatus): string { return 'ps--' + s.toLowerCase().replace(/\s+/g, '-'); }
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}` : '–'; }
  typeIcon(t: string) {
    return ({ 'Hot Work Permit': Flame, 'Work at Height': Building2, 'Confined Space': ShieldCheck, 'Electrical Permit': Zap, 'Lifting Permit': Hammer } as Record<string, typeof Flame>)[t] ?? FileText;
  }
  initials(n: string): string { return n.split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase(); }

  /** Compliance ring (r=52). */
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Open / edit =====

  view_(p: Permit): void {
    this.openId = p.id;
    this.tab = 'details';
    this.editing = false;
    this.menuFor = '';
    setTimeout(() => document.getElementById('pm-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; this.editing = false; }

  edit(p: Permit): void {
    this.view_(p);
    this.draft = structuredClone(p);
    this.editing = true;
  }

  saveEdit(): void {
    const d = this.draft;
    const p = this.open;
    if (!d || !p) return void this.showToast('Click Edit to change this permit.', true);
    if (!d.title.trim() || !d.validFrom || !d.validTo || d.validTo <= d.validFrom) return void this.showToast('Enter a title and a validity end after the start.', true);
    Object.assign(p, d);
    this.editing = false;
    this.draft = null;
    this.showToast(`${p.id} saved.`);
  }

  cancelEdit(): void { this.editing = false; this.draft = null; }

  /** Model the details form edits: the draft while editing, otherwise the permit. */
  get f(): Permit { return (this.editing && this.draft) || (this.open as Permit); }

  toggleCheck(p: Permit, i: number): void {
    p.checklist[i].done = !p.checklist[i].done;
    this.log(p, `${p.checklist[i].item} marked ${p.checklist[i].done ? 'complete' : 'incomplete'}.`);
  }

  setStatus(p: Permit, s: PermitStatus): void {
    p.status = s;
    this.menuFor = '';
    this.log(p, `Status changed to ${s}.`);
    this.showToast(`${p.id} marked as ${s}.`);
  }

  extend(p: Permit): void {
    const d = new Date(p.validTo);
    d.setDate(d.getDate() + 1);
    p.validTo = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${p.validTo.slice(11, 16)}`;
    if (p.status === 'Expired' || p.status === 'Expiring Soon') p.status = 'Active';
    this.log(p, `Extended to ${this.fmt(p.validTo)}.`);
    this.showToast(`${p.id} extended by one day.`);
  }

  close(p: Permit): void {
    if (this.pct(p) < 100) return void this.showToast('Complete the checklist before closing the permit.', true);
    this.setStatus(p, 'Closed');
  }

  clone(p: Permit): void {
    const next = this.nextId();
    const copy: Permit = { ...structuredClone(p), id: next, status: 'Draft', checklist: p.checklist.map((c) => ({ ...c, done: false })), activity: [{ at: nowStamp(), by: p.owner, text: `Cloned from ${p.id}.` }] };
    this.permits = [copy, ...this.permits];
    this.menuFor = '';
    this.showToast(`${next} created as a draft copy of ${p.id}.`);
    this.view_(copy);
  }

  print(): void { window.print(); }

  addDoc(p: Permit, e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    p.docs = [...p.docs, { name: file.name, size: file.size > 1_048_576 ? `${(file.size / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(file.size / 1024))} KB` }];
    this.log(p, `${file.name} uploaded.`);
    this.showToast(`${file.name} added to ${p.id}.`);
  }

  removeDoc(p: Permit, i: number): void { p.docs = p.docs.filter((_, k) => k !== i); }

  private log(p: Permit, text: string): void { p.activity = [{ at: nowStamp(), by: p.owner, text }, ...p.activity]; }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  // ===== New permit =====

  private blankForm() {
    return { title: '', type: TYPES[0], category: CATEGORIES[0], job: '', location: LOCATIONS[0], validFrom: '', validTo: '', owner: OWNERS[0], description: '' };
  }

  private nextId(): string {
    const n = Math.max(0, ...this.permits.map((p) => Number(p.id.split('-')[2]) || 0)) + 1;
    return `PRM-2026-${String(n).padStart(4, '0')}`;
  }

  openDialog(): void {
    this.form = this.blankForm();
    this.showErrors = false;
    this.dialogOpen = true;
  }

  savePermit(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.title.trim() || !f.job.trim() || !f.validFrom || !f.validTo || f.validTo <= f.validFrom) return;
    const p = permit({
      id: this.nextId(), title: f.title.trim(), type: f.type, category: f.category, job: f.job.trim().toUpperCase(), jobTitle: f.title.trim(), location: f.location,
      validFrom: f.validFrom, validTo: f.validTo, status: 'Draft', owner: f.owner, description: f.description.trim() || f.title.trim(), done: 0,
    });
    p.approvals = p.approvals.map((a, i) => ({ ...a, done: i === 0 }));
    p.docs = [];
    this.permits = [p, ...this.permits];
    this.dialogOpen = false;
    this.showToast(`${p.id} created as a draft.`);
    this.view_(p);
  }

  // ===== Export =====

  exportCsv(): void {
    const head = ['Permit No', 'Title', 'Type', 'Category', 'Job', 'Location', 'Valid From', 'Valid To', 'Status', 'Compliance %'];
    const rows = this.filtered.map((p) => [p.id, p.title, p.type, p.category, p.job, p.location, p.validFrom, p.validTo, p.status, this.pct(p)]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = 'permits.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialogOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}

function pad(n: number): string { return String(n).padStart(2, '0'); }
function nowStamp(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}
