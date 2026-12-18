import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Calendar,
  CalendarClock,
  ChartColumn,
  Check,
  CircleAlert,
  CircleCheck,
  ClipboardList,
  Cog,
  Eye,
  FileText,
  Flag,
  LayoutGrid,
  List,
  MapPin,
  Package,
  Paperclip,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Target,
  TriangleAlert,
  User,
  UserPlus,
  Users,
  X,
  Zap,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { ActionStatus, Issue, IssuePriority, IssueStatus, SlaState } from './issue.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type Tab = 'details' | 'impact' | 'investigation' | 'resolution' | 'sla' | 'attachments' | 'activity';
type Dialog = 'log' | 'update' | 'delay' | null;

const TYPES = ['Equipment Issue', 'Material Issue', 'Quality Issue', 'Resource Issue', 'Infrastructure Issue'];
const PRIORITIES: IssuePriority[] = ['Critical', 'High', 'Medium', 'Low'];
const STATUSES: IssueStatus[] = ['Open', 'Assigned', 'In Progress', 'Resolved', 'Closed'];
const LOCATIONS = ['Production Line A', 'Packing Zone', 'QC Lab', 'Assembly Line 2', 'Riverside Plant – Zone B'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

function make(p: Pick<Issue, 'id' | 'title' | 'type' | 'job' | 'jobTitle' | 'asset' | 'location' | 'priority' | 'delay' | 'status' | 'slaDue'> & Partial<Issue>): Issue {
  const day = rd('2026-11-16');
  const order: IssueStatus[] = ['Open', 'Assigned', 'In Progress', 'Resolved', 'Closed'];
  const reached = order.indexOf(p.status);
  const times = ['10:24', '10:40', '11:15', '16:30', '17:00'];
  return {
    source: 'WIP / Job Execution', assetName: '', reportedBy: 'Aarav Mehta', reportedOn: `${day}T10:24`, description: p.title + '.', productionImpact: 'Partial stoppage',
    revisedCompletion: p.slaDue, costImpact: 1200, rootCause: 'Preliminary cause to be confirmed after inspection.',
    steps: order.map((s, i) => ({ status: s, at: i <= reached ? `${day}T${times[i]}` : '' })),
    actions: [
      { item: 'Inspect and diagnose', owner: 'Maintenance', target: `${day}T14:00`, status: 'Completed' },
      { item: 'Corrective repair / replacement', owner: 'Maintenance', target: `${day}T16:00`, status: 'In Progress' },
      { item: 'Verification test', owner: 'Operations', target: `${day}T17:30`, status: 'Pending' },
      { item: 'Resume production & monitor', owner: 'Operations', target: `${day}T18:00`, status: 'Pending' },
    ],
    slaTargetHrs: 8, elapsedHrs: 6.75, attachments: [`Photo – ${p.id}.jpg`, `Inspection Note – ${p.id}.pdf`],
    history: [{ at: `${day}T10:24`, by: 'Aarav Mehta', text: 'Issue logged.' }],
    ...p,
  };
}

/** Demo issues, kept in memory until the issues API is wired up. */
const ISSUES: Issue[] = mockOnly(() => [
  make({ id: 'ISS-1045', title: 'Conveyor Motor Overheating', type: 'Equipment Issue', job: 'JO-000784', jobTitle: 'Conveyor Changeover', asset: 'MTR-001', assetName: 'Conveyor Motor', location: 'Production Line A', priority: 'Critical', delay: 8, status: 'In Progress', slaDue: rd('2026-11-18T18:00'), description: 'Conveyor motor temperature is above the configured threshold (92°C). Production impacted.', productionImpact: 'Partial stoppage (Line A – 60% capacity)', costImpact: 1200, rootCause: 'High bearing temperature due to inadequate lubrication.\nFinal root cause to be confirmed after inspection.' }),
  make({ id: 'ISS-1044', title: 'Material shortage – Packing', type: 'Material Issue', job: 'JO-000783', jobTitle: 'HVAC Filter Replacement', asset: '', location: 'Packing Zone', priority: 'High', delay: 6, status: 'In Progress', slaDue: rd('2026-11-18T16:00'), reportedBy: 'Meera Iyer' }),
  make({ id: 'ISS-1043', title: 'QC inspection failed', type: 'Quality Issue', job: 'JO-000782', jobTitle: 'QC Inspection – Line A', asset: 'CNC-001', location: 'QC Lab', priority: 'High', delay: 4, status: 'Open', slaDue: rd('2026-11-17T17:00'), reportedBy: 'Ravi Menon', elapsedHrs: 2 }),
  make({ id: 'ISS-1042', title: 'Operator unavailability', type: 'Resource Issue', job: 'JO-000781', jobTitle: 'Tank Cleaning', asset: '', location: 'Assembly Line 2', priority: 'Medium', delay: 2, status: 'In Progress', slaDue: rd('2026-11-17T14:00'), reportedBy: 'Vikram Joshi' }),
  make({ id: 'ISS-1041', title: 'Power interruption (Utility)', type: 'Infrastructure Issue', job: 'JO-000780', jobTitle: 'Electrical Isolation (LOTO)', asset: '', location: 'Riverside Plant – Zone B', priority: 'Critical', delay: 10, status: 'Resolved', slaDue: rd('2026-11-17T12:30'), reportedBy: 'Maya Das', elapsedHrs: 7 }),
], []);

@Component({
  selector: 'app-issues-delays',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './issues-delays.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './issues-delays.css', '../shared/wip-purple-theme.css'],
})
export class IssuesDelays implements OnDestroy {
  readonly icons = {
    Calendar, CalendarClock, ChartColumn, Check, CircleAlert, CircleCheck, ClipboardList, Cog, Eye, FileText, Flag, LayoutGrid, List, MapPin, Package, Paperclip, Pencil, Plus,
    RotateCcw, Search, Settings, ShieldCheck, Target, TriangleAlert, User, UserPlus, Users, X, Zap,
  };

  readonly types = TYPES;
  readonly priorities = PRIORITIES;
  readonly statuses = STATUSES;
  readonly locations = LOCATIONS;
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'details', label: 'Details' }, { key: 'impact', label: 'Impact & Delay' }, { key: 'investigation', label: 'Investigation & Root Cause' },
    { key: 'resolution', label: 'Resolution & Action Plan' }, { key: 'sla', label: 'SLA & Escalation' }, { key: 'attachments', label: 'Attachments' },
    { key: 'activity', label: 'Activity & History' },
  ];

  /** Plant-wide figures for the header (the list holds only recent issues). */
  readonly summary = { total: 128, resolved: 76, inProgress: 26, overdue: 14, delays: 7, sla: 93.4 };

  issues: Issue[] = ISSUES;

  search = '';
  fType = '';
  fPriority = '';
  fJob = '';
  fLocation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: Tab = 'details';
  editing = false;
  draft: Issue | null = null;

  dialog: Dialog = null;
  showErrors = false;
  form = this.blank();
  note = '';
  delayHrs = 0;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Filtering =====

  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private inSite(location: string): boolean { return !siteIdOf(location) || this.siteScope.matches(location); }
  /** Date range chosen in the header: issues reported in it. */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open issue that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { const o = this.open; if (o && (!this.inSite(o.location) || !this.dateScope.matches(o.reportedOn))) this.closeDetail(); });
  });

  get jobs(): string[] { return [...new Set(this.issues.map((i) => i.job))].sort(); }

  get filtered(): Issue[] {
    const q = this.search.trim().toLowerCase();
    return this.issues.filter(
      (i) =>
        this.inSite(i.location) && this.dateScope.matches(i.reportedOn) &&
        (!this.fType || i.type === this.fType) && (!this.fPriority || i.priority === this.fPriority) && (!this.fJob || i.job === this.fJob) &&
        (!this.fLocation || i.location === this.fLocation) && (!this.fStatus || i.status === this.fStatus) &&
        (!q || `${i.id} ${i.title} ${i.job} ${i.asset}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void { this.search = this.fType = this.fPriority = this.fJob = this.fLocation = this.fStatus = ''; }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((i) => this.selected.has(i.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((i) => (on ? this.selected.add(i.id) : this.selected.delete(i.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Display helpers =====

  priorityClass(p: IssuePriority): string { return 'pr--' + p.toLowerCase(); }
  statusClass(s: IssueStatus): string { return 'is--' + s.toLowerCase().replace(/\s+/g, '-'); }
  actionClass(s: ActionStatus): string { return 'ac--' + s.toLowerCase().replace(/\s+/g, '-'); }
  typeIcon(t: string) {
    return ({ 'Equipment Issue': Settings, 'Material Issue': Package, 'Quality Issue': ShieldCheck, 'Resource Issue': Users, 'Infrastructure Issue': Zap } as Record<string, typeof Settings>)[t] ?? CircleAlert;
  }
  fmtDate(s: string): string {
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MONTHS[m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)} ${s.slice(11, 16)}` : '–'; }
  short(s: string): string { return s ? `${pad(Number(s.slice(8, 10)))}-${MONTHS[Number(s.slice(5, 7)) - 1]}` : ''; }
  hhmm(s: string): string { return s ? s.slice(11, 16) : ''; }
  money(n: number): string { return n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
  stepState(i: Issue, idx: number): 'done' | 'now' | 'todo' {
    const reached = i.steps.filter((s) => s.at).length;
    return idx < reached - 1 ? 'done' : idx === reached - 1 ? 'now' : 'todo';
  }

  // ===== SLA =====

  slaPct(i: Issue): number { return Math.min(100, Math.round((i.elapsedHrs / i.slaTargetHrs) * 100)); }
  slaState(i: Issue): SlaState { const p = this.slaPct(i); return i.status === 'Resolved' || i.status === 'Closed' ? 'On Track' : p >= 100 ? 'Breached' : p >= 85 ? 'At Risk' : 'On Track'; }
  slaClass(s: SlaState): string { return s === 'On Track' ? 'is--resolved' : s === 'At Risk' ? 'is--in-progress' : 'pr--critical'; }
  elapsedText(i: Issue): string { const h = Math.floor(i.elapsedHrs); return `${h} hrs ${Math.round((i.elapsedHrs - h) * 60)} min`; }
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Detail =====

  get open(): Issue | null { return this.issues.find((i) => i.id === this.openId) ?? null; }
  get f(): Issue { return (this.editing && this.draft) || (this.open as Issue); }

  view_(i: Issue, tab: Tab = 'details'): void {
    this.openId = i.id;
    this.tab = tab;
    this.editing = false;
    this.draft = null;
    this.menuFor = '';
    setTimeout(() => document.getElementById('is-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; this.editing = false; }

  edit(i: Issue): void {
    this.view_(i);
    this.draft = structuredClone(i);
    this.editing = true;
  }

  saveEdit(): void {
    const d = this.draft;
    const i = this.open;
    if (!d || !i) return;
    if (!d.title.trim()) return void this.showToast('Enter a title.', true);
    Object.assign(i, d);
    this.editing = false;
    this.draft = null;
    this.log(i, 'Issue details updated.');
    this.showToast(`${i.id} saved.`);
  }

  cancelEdit(): void { this.editing = false; this.draft = null; }

  private log(i: Issue, text: string): void { i.history = [{ at: this.nowStamp(), by: i.reportedBy, text }, ...i.history]; }

  setStatus(i: Issue, s: IssueStatus): void {
    i.status = s;
    const idx = STATUSES.indexOf(s);
    i.steps.forEach((st, k) => (st.at = k <= idx ? st.at || this.nowStamp() : ''));
    this.menuFor = '';
    this.log(i, `Status changed to ${s}.`);
    this.showToast(`${i.id} marked as ${s}.`);
  }

  assign(i: Issue): void {
    if (i.status === 'Open') this.setStatus(i, 'Assigned');
    else this.showToast(`${i.id} is already ${i.status.toLowerCase()}.`);
  }

  resolve(i: Issue): void {
    if (i.actions.some((a) => a.status !== 'Completed')) return void this.showToast('Complete all actions before resolving the issue.', true);
    this.setStatus(i, 'Resolved');
  }

  cycleAction(i: Issue, k: number): void {
    const a = i.actions[k];
    a.status = a.status === 'Pending' ? 'In Progress' : a.status === 'In Progress' ? 'Completed' : 'Pending';
    this.log(i, `Action "${a.item}" set to ${a.status}.`);
  }

  openDialog(d: Dialog): void {
    this.form = this.blank();
    this.note = '';
    this.delayHrs = this.open?.delay ?? 0;
    this.showErrors = false;
    this.dialog = d;
  }

  saveUpdate(): void {
    const i = this.open;
    this.showErrors = true;
    if (!i || !this.note.trim()) return;
    this.log(i, this.note.trim());
    this.dialog = null;
    this.showToast(`Update added to ${i.id}.`);
  }

  saveDelay(): void {
    const i = this.open;
    this.showErrors = true;
    if (!i || this.delayHrs <= 0) return;
    i.delay = this.delayHrs;
    this.log(i, `Delay raised: +${this.delayHrs} hrs.`);
    this.dialog = null;
    this.showToast(`Delay of ${this.delayHrs} hrs raised on ${i.job}.`);
  }

  attach(i: Issue, e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    i.attachments = [...i.attachments, file.name];
    this.log(i, `${file.name} attached.`);
    this.showToast(`${file.name} attached to ${i.id}.`);
  }

  // ===== New issue =====

  private blank() {
    return { title: '', type: TYPES[0], job: '', asset: '', location: LOCATIONS[0], priority: 'Medium' as IssuePriority, delay: 0, description: '' };
  }

  private nextId(): string {
    const n = Math.max(1000, ...this.issues.map((i) => Number(i.id.split('-')[1]) || 0)) + 1;
    return `ISS-${n}`;
  }

  private nowStamp(): string {
    const d = new Date();
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  saveLog(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.title.trim() || !f.job.trim()) return;
    const now = this.nowStamp();
    const due = new Date(Date.now() + 8 * 3_600_000);
    const i = make({
      id: this.nextId(), title: f.title.trim(), type: f.type, job: f.job.trim().toUpperCase(), jobTitle: f.job.trim().toUpperCase(), asset: f.asset.trim().toUpperCase(), location: f.location,
      priority: f.priority, delay: f.delay, status: 'Open', slaDue: `${due.getFullYear()}-${pad(due.getMonth() + 1)}-${pad(due.getDate())}T${pad(due.getHours())}:${pad(due.getMinutes())}`,
      reportedOn: now, description: f.description.trim() || f.title.trim(), elapsedHrs: 0, history: [{ at: now, by: 'Aarav Mehta', text: 'Issue logged.' }],
    });
    i.steps = i.steps.map((s, k) => ({ ...s, at: k === 0 ? now : '' }));
    this.issues = [i, ...this.issues];
    this.dialog = null;
    this.showToast(`${i.id} logged.`);
    this.view_(i);
  }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  exportCsv(): void {
    const head = ['Issue ID', 'Title', 'Type', 'Job Order', 'Asset', 'Location', 'Priority', 'Delay (hrs)', 'Status', 'SLA Due'];
    const rows = this.filtered.map((i) => [i.id, i.title, i.type, i.job, i.asset, i.location, i.priority, i.delay, i.status, i.slaDue]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = 'issues.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialog = null; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
