import { Component, HostListener, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  Calendar,
  CalendarCheck,
  ChevronLeft,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  CircleDot,
  ClipboardCheck,
  ClipboardList,
  Clock,
  Download,
  Flag,
  LayoutGrid,
  ListChecks,
  MapPin,
  Plus,
  Repeat,
  Search,
  Settings,
  Timer,
  TriangleAlert,
  User,
  UserPlus,
  X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { Inspection } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, initials, pillClass } from '../shared/insp-utils';

/** Kanban columns; Draft / Cancelled tasks are only visible in the list. */
const COLUMNS = ['Scheduled', 'In Progress', 'Overdue', 'Completed'] as const;
const STEPS = ['Assigned', 'In Progress', 'Findings', 'Action', 'Closed'];

@Component({
  selector: 'app-insp-task-board',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './task-board.html',
  styleUrls: ['../shared/insp-page.css', './task-board.css']
})
export class TaskBoardPage {
  private readonly api = inject(InspectionApi);
  private readonly router = inject(Router);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header */
  private readonly dateScope = inject(DateScopeService);
  readonly store = this.api.inspections;

  readonly icons = {
    Calendar, CalendarCheck, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, CircleDot, ClipboardCheck, ClipboardList, Clock,
    Download, Flag, LayoutGrid, ListChecks, MapPin, Plus, Repeat, Search, Settings, Timer, TriangleAlert, User, UserPlus, X
  };
  readonly pillClass = pillClass;
  readonly fmtDate = fmtDate;
  readonly initials = initials;
  readonly columns = COLUMNS;
  readonly steps = STEPS;
  readonly pager = new Pager(8);

  readonly tab = signal<'list' | 'kanban'>('list');
  readonly search = signal('');
  readonly statusFilter = signal('');
  readonly inspectorFilter = signal('');
  readonly selectedId = signal<string | null>(null);
  readonly detailOpen = signal(true);
  readonly checked = signal<Set<string>>(new Set());
  readonly assignOpen = signal(false);
  readonly assignee = signal('');
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.store.load();
    // a new header site or date range resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.pager.page = 1;
        this.checked.set(new Set());
      });
    });
  }

  /** Header site and date range (upcoming inspections stay visible) */
  readonly rows = computed(() => this.api.datedInspections().filter((i) => i.status !== 'Draft'));

  readonly inspectors = computed(() => [...new Set(this.rows().map((i) => i.assignedTo).filter(Boolean))].sort());

  readonly kpis = computed(() => {
    const r = this.rows();
    const n = r.length || 1;
    const count = (s: string) => r.filter((i) => i.status === s).length;
    const pct = (c: number) => `${((c / n) * 100).toFixed(1)}%`;
    const done = count('Completed'), prog = count('In Progress'), pend = count('Scheduled'), over = count('Overdue');
    return { total: r.length, done, prog, pend, over, donePct: pct(done), progPct: pct(prog), pendPct: pct(pend), overPct: pct(over) };
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.statusFilter();
    const who = this.inspectorFilter();
    return this.rows()
      .filter(
        (i) =>
          (!q || `${i.inspectionCode} ${i.title} ${i.assetName} ${i.location} ${i.assignedTo}`.toLowerCase().includes(q)) &&
          (!st || this.statusLabel(i) === st) &&
          (!who || i.assignedTo === who)
      )
      .sort((a, b) => (a.dueDate ?? '').localeCompare(b.dueDate ?? '') || a.inspectionCode.localeCompare(b.inspectionCode));
  });

  readonly selected = computed(() => this.rows().find((i) => i.id === this.selectedId()) ?? this.filtered().at(0) ?? null);

  readonly allChecked = computed(() => {
    const page = this.pager.slice(this.filtered());
    return page.length > 0 && page.every((i) => this.checked().has(i.id));
  });

  /** Items per kanban column. */
  readonly board = computed(() =>
    COLUMNS.map((c) => ({ name: c, label: c === 'Scheduled' ? 'Pending' : c, items: this.filtered().filter((i) => i.status === c) }))
  );

  /** 'Scheduled' is shown to users as 'Pending'. */
  statusLabel(i: Inspection): string {
    return i.status === 'Scheduled' ? 'Pending' : (i.status ?? '');
  }

  statusPill(i: Inspection): string {
    return this.pillClass(i.status === 'Scheduled' ? 'Scheduled' : i.status);
  }

  priorityClass(p: string): string {
    return 'prio prio--' + (p || 'medium').toLowerCase();
  }

  /** Index of the current step (0..4) in the Assigned → Closed workflow. */
  stepIndex(i: Inspection): number {
    if (i.status === 'Completed') return i.findingsCount > 0 ? 3 : 4;
    if (i.status === 'In Progress' || i.status === 'Overdue') return i.findingsCount > 0 ? 2 : 1;
    return 0;
  }

  stepDate(i: Inspection, idx: number): string {
    const short = (v: string | null) => (v ? fmtDate(v).slice(0, 6) : '');
    if (idx === 0) return short(i.scheduledStart ?? i.createdAt ?? null);
    if (idx === 1) return short(i.startedAt);
    if (idx === 4) return short(i.completedAt);
    return '';
  }

  duration(i: Inspection): string {
    const a = i.scheduledStart ? new Date(i.scheduledStart).getTime() : NaN;
    const b = i.scheduledEnd ? new Date(i.scheduledEnd).getTime() : NaN;
    if (isNaN(a) || isNaN(b) || b <= a) return '—';
    const m = Math.round((b - a) / 60000);
    return m >= 60 && m % 60 === 0 ? `${m / 60} Hours` : `${m} Minutes`;
  }

  select(i: Inspection): void {
    this.selectedId.set(i.id);
    this.detailOpen.set(true);
  }

  resetPage(): void {
    this.pager.page = 1;
  }

  pageButtons(total: number): number[] {
    const last = this.pager.pages(total);
    if (last <= 7) return this.pager.pageList(total);
    const cur = this.pager.page;
    const start = Math.max(1, Math.min(cur - 2, last - 5));
    const end = Math.min(last - 1, start + 4);
    const out: number[] = [];
    for (let p = start; p <= end; p++) out.push(p);
    if (start > 1) out.unshift(...(start > 2 ? [1, 0] : [1]));
    if (end < last - 1) out.push(0);
    out.push(last);
    return out;
  }

  // ===== Selection =====
  isChecked(id: string): boolean {
    return this.checked().has(id);
  }

  toggleCheck(id: string): void {
    const s = new Set(this.checked());
    s.has(id) ? s.delete(id) : s.add(id);
    this.checked.set(s);
  }

  toggleAll(): void {
    const all = this.allChecked();
    const s = new Set(this.checked());
    this.pager.slice(this.filtered()).forEach((i) => (all ? s.delete(i.id) : s.add(i.id)));
    this.checked.set(s);
  }

  // ===== Actions =====
  @HostListener('document:keydown.escape')
  closeAssign(): void {
    this.assignOpen.set(false);
  }

  openBulkAssign(): void {
    if (!this.checked().size) {
      this.flash('Select one or more tasks first.');
      return;
    }
    this.assignee.set('');
    this.assignOpen.set(true);
  }

  confirmBulkAssign(): void {
    const who = this.assignee().trim();
    if (!who) return;
    const targets = this.rows().filter((i) => this.checked().has(i.id));
    let done = 0;
    for (const t of targets) {
      this.store.save({ ...t, assignedTo: who }).subscribe({
        next: () => {
          if (++done === targets.length) this.flash(`Assigned ${done} task${done === 1 ? '' : 's'} to ${who}.`);
        },
        error: (e) => this.flash(apiErrorMessage(e))
      });
    }
    this.assignOpen.set(false);
    this.checked.set(new Set());
  }

  exportCsv(): void {
    downloadCsv(
      'inspection-tasks.csv',
      this.filtered().map((i) => ({
        'Task ID': i.inspectionCode,
        'Inspection Type': i.inspectionTypeName,
        Asset: i.assetName,
        Location: i.location,
        'Assigned To': i.assignedTo,
        'Due Date': fmtDate(i.dueDate),
        Status: this.statusLabel(i),
        Priority: i.priority
      }))
    );
  }

  createTask(): void {
    this.router.navigate(['/inspection/new']);
  }

  openExecution(i: Inspection): void {
    this.router.navigate(['/inspection/execution'], { queryParams: { code: i.inspectionCode } });
  }

  openFindings(i: Inspection): void {
    this.router.navigate(['/inspection/findings'], { queryParams: { code: i.inspectionCode } });
  }

  completeTask(i: Inspection): void {
    if (i.status === 'Completed') return;
    this.store.save({ ...i, status: 'Completed', completedAt: new Date().toISOString() }).subscribe({
      next: () => this.flash(`${i.inspectionCode} marked complete.`),
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  private flash(msg: string): void {
    this.toast.set(msg);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 4000);
  }
}
