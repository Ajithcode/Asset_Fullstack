import { Component, HostListener, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  CalendarCheck,
  CalendarClock,
  CalendarDays,
  CalendarPlus,
  CircleAlert,
  CircleCheck,
  CircleMinus,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ClipboardCheck,
  ClipboardList,
  Download,
  Ellipsis,
  Pencil,
  Plus,
  Search,
  Settings,
  Trash2,
  X
} from 'lucide-angular';
import { InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { Inspection, InspectionPlan } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, isoDay } from '../shared/insp-utils';
import { ScheduleCalendar } from './schedule-calendar';

const CLOSED = ['Completed', 'Cancelled'];
const FREQUENCIES = ['Daily', 'Weekly', 'Monthly', 'Quarterly', 'Semi-annually', 'Annually'];
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const TYPE_PILL: Record<string, string> = {
  safety: 'cat--green-soft',
  condition: 'cat--sky',
  regulatory: 'cat--blue',
  environmental: 'cat--green',
  facility: 'cat--pink',
  preventive: 'cat--yellow',
  quality: 'cat--indigo',
  operational: 'cat--orange'
};

interface MiniCell {
  day: string;
  date: number;
  inMonth: boolean;
  dots: string[];
}

function blankPlan(): Partial<InspectionPlan> {
  return {
    planName: '',
    inspectionTypeName: '',
    category: '',
    frequency: '',
    assetCount: 1,
    nextDueDate: null,
    startDate: isoDay(new Date()),
    endDate: null,
    assetScope: 'asset',
    inspectorName: '',
    checklistCode: '',
    checklistName: '',
    leadTimeDays: 3,
    autoGenerate: true,
    isActive: true,
    status: 'Active'
  };
}

/** Inspection Plan & Schedule: KPI strip, plan list / schedule calendar, mini calendar and inline plan form. */
@Component({
  selector: 'app-insp-plans-schedules',
  imports: [FormsModule, RouterLink, LucideAngularModule, ScheduleCalendar],
  templateUrl: './plans-schedules.html',
  styleUrls: ['../shared/insp-page.css', './plans-schedules.css']
})
export class PlansSchedulesPage {
  private readonly api = inject(InspectionApi);
  readonly icons = {
    CalendarCheck, CalendarClock, CalendarDays, CalendarPlus, CircleAlert, CircleCheck, CircleMinus, ChevronDown, ChevronLeft, ChevronRight,
    ClipboardCheck, ClipboardList, Download, Ellipsis, Pencil, Plus, Search, Settings, Trash2, X
  };
  readonly fmtDate = fmtDate;
  readonly frequencies = FREQUENCIES;
  readonly weekHeads = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

  readonly plans = this.api.plans;
  readonly inspections = this.api.inspections;
  /** Inspections at the site chosen in the header (plans carry no site, so they all stay) */
  readonly scopedInspections = this.api.scopedInspections;
  private readonly today = isoDay(new Date());
  readonly todayIso = this.today;
  readonly typeList = this.api.types.items;
  private readonly weekEnd = (() => {
    const d = new Date();
    d.setDate(d.getDate() + ((7 - d.getDay()) % 7));
    return isoDay(d);
  })();

  readonly tab = signal<'list' | 'calendar'>('list');
  readonly search = signal('');
  readonly statusFilter = signal<'Active' | 'Inactive' | ''>('');
  readonly menuId = signal<string | null>(null);
  readonly confirmDeleteId = signal<string | null>(null);
  readonly checked = signal<Set<string>>(new Set());
  readonly toast = signal<string | null>(null);
  readonly pager = new Pager(10);
  private toastTimer?: ReturnType<typeof setTimeout>;

  form: Partial<InspectionPlan> = blankPlan();
  formError = '';
  saving = false;

  // mini calendar
  readonly cursor = signal(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
  readonly miniTitle = computed(() => `${MONTHS[this.cursor().getMonth()]} ${this.cursor().getFullYear()}`);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const status = this.statusFilter();
    return this.api.scopedPlans().filter((p) => {
      if (status === 'Active' && !this.isActive(p)) return false;
      if (status === 'Inactive' && this.isActive(p)) return false;
      if (!q) return true;
      return [p.planName, p.planCode, p.category, p.inspectionTypeName, p.inspectorName].some((v) => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly people = computed(() => {
    const names = new Set<string>();
    this.plans.items().forEach((p) => p.inspectorName && names.add(p.inspectorName));
    this.inspections.items().forEach((i) => i.assignedTo && names.add(i.assignedTo));
    this.api.findings.items().forEach((f) => f.owner && names.add(f.owner));
    return [...names].sort();
  });

  private dayOf(i: Inspection): string {
    const v = i.scheduledStart || i.dueDate;
    return v ? v.slice(0, 10) : '';
  }

  private evClass(i: Inspection): string {
    const day = this.dayOf(i);
    const st = i.status || 'Scheduled';
    if (st === 'Completed') return 'd-done';
    if (st === 'Overdue' || (!CLOSED.includes(st) && st !== 'In Progress' && !!day && day < this.today)) return 'd-over';
    return 'd-sched';
  }

  readonly kpis = computed(() => {
    const t = this.today;
    const month = t.slice(0, 7);
    const day = (v: string | null) => (v ? v.slice(0, 10) : '');
    const plans = this.api.scopedPlans();
    const active = plans.filter((p) => this.isActive(p));
    const insp = this.scopedInspections();
    const open = insp.filter((i) => !CLOSED.includes(i.status ?? ''));
    const dueWeek = open.filter((i) => day(i.dueDate) >= t && day(i.dueDate) <= this.weekEnd);
    const plannedWeek = active.filter(
      (p) => day(p.nextDueDate) >= t && day(p.nextDueDate) <= this.weekEnd && !dueWeek.some((i) => i.planCode === p.planCode)
    );
    const overdue =
      open.filter((i) => i.status === 'Overdue' || (i.status !== 'In Progress' && !!i.dueDate && day(i.dueDate) < t)).length +
      active.filter((p) => !!p.nextDueDate && day(p.nextDueDate) < t).length;
    const completed = insp.filter((i) => i.status === 'Completed').length;
    const countable = insp.filter((i) => i.status !== 'Cancelled' && i.status !== 'Draft').length;
    return {
      total: plans.length,
      active: active.length,
      scheduledMonth: insp.filter((i) => this.dayOf(i).startsWith(month) && i.status !== 'Cancelled').length,
      dueWeek: dueWeek.length + plannedWeek.length,
      overdue,
      rate: countable ? Math.round((completed / countable) * 1000) / 10 : 0,
      scheduled: insp.filter((i) => this.evClass(i) === 'd-sched').length,
      completed,
      overdueInsp: insp.filter((i) => this.evClass(i) === 'd-over').length
    };
  });

  readonly miniCells = computed<MiniCell[]>(() => {
    const first = this.cursor();
    const offset = first.getDay();
    const daysInMonth = new Date(first.getFullYear(), first.getMonth() + 1, 0).getDate();
    const count = Math.ceil((offset + daysInMonth) / 7) * 7;
    const byDay = new Map<string, string[]>();
    for (const i of this.scopedInspections()) {
      const d = this.dayOf(i);
      if (!d || i.status === 'Cancelled') continue;
      const arr = byDay.get(d) ?? [];
      const c = this.evClass(i);
      if (!arr.includes(c)) arr.push(c);
      byDay.set(d, arr);
    }
    return Array.from({ length: count }, (_, k) => {
      const d = new Date(first.getFullYear(), first.getMonth(), 1 - offset + k);
      const day = isoDay(d);
      return { day, date: d.getDate(), inMonth: d.getMonth() === first.getMonth(), dots: byDay.get(day) ?? [] };
    });
  });

  constructor() {
    this.api.plans.load();
    this.api.inspections.load();
    this.api.types.load();
    this.api.checklists.load();
    this.api.findings.load();
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuId.set(null);
  }

  isActive(p: InspectionPlan): boolean {
    return p.isActive && p.status !== 'Inactive';
  }

  planStatus(p: InspectionPlan): string {
    return this.isActive(p) ? 'Active' : 'Inactive';
  }

  typeClass(name: string): string {
    const t = this.api.types.items().find((x) => x.inspectionTypeName === name);
    const key = ((t?.category || '') || name).toLowerCase();
    const hit = Object.keys(TYPE_PILL).find((k) => key.includes(k));
    return 'cat ' + (hit ? TYPE_PILL[hit] : 'cat--grey');
  }

  resetPage(): void {
    this.pager.page = 1;
  }

  moveMonth(step: number): void {
    const c = this.cursor();
    this.cursor.set(new Date(c.getFullYear(), c.getMonth() + step, 1));
  }

  isChecked(id: string): boolean {
    return this.checked().has(id);
  }

  toggleCheck(id: string): void {
    const s = new Set(this.checked());
    if (!s.delete(id)) s.add(id);
    this.checked.set(s);
  }

  allChecked(): boolean {
    const rows = this.pager.slice(this.filtered());
    return rows.length > 0 && rows.every((p) => this.checked().has(p.id));
  }

  toggleAll(): void {
    const rows = this.pager.slice(this.filtered());
    const all = this.allChecked();
    const s = new Set(this.checked());
    rows.forEach((p) => (all ? s.delete(p.id) : s.add(p.id)));
    this.checked.set(s);
  }

  toggleMenu(id: string, ev: Event): void {
    ev.stopPropagation();
    this.menuId.update((cur) => (cur === id ? null : id));
    this.confirmDeleteId.set(null);
  }

  // ===== Form =====
  openNew(): void {
    this.form = blankPlan();
    this.formError = '';
  }

  edit(p: InspectionPlan): void {
    this.menuId.set(null);
    this.form = {
      ...p,
      nextDueDate: p.nextDueDate ? p.nextDueDate.slice(0, 10) : null,
      startDate: p.startDate ? p.startDate.slice(0, 10) : null,
      endDate: p.endDate ? p.endDate.slice(0, 10) : null,
      assetScope: p.assetScope ?? 'asset'
    };
    this.formError = '';
    this.tab.set('list');
  }

  pickType(name: string): void {
    this.form.inspectionTypeName = name;
    const t = this.api.types.items().find((x) => x.inspectionTypeName === name);
    if (!t) return;
    if (!this.form.category) this.form.category = t.category;
    if (!this.form.id && !this.form.frequency && FREQUENCIES.includes(t.defaultFrequency)) this.form.frequency = t.defaultFrequency;
    if (!this.form.checklistCode && t.defaultChecklistCode) {
      this.form.checklistCode = t.defaultChecklistCode;
      this.form.checklistName = t.defaultChecklistName;
    }
  }

  hasType(name: string): boolean {
    return this.api.types.items().some((t) => t.inspectionTypeName === name);
  }

  peopleList(): string[] {
    const names = this.people();
    return this.form.inspectorName && !names.includes(this.form.inspectorName) ? [this.form.inspectorName, ...names] : names;
  }

  savePlan(): void {
    const f = this.form;
    if (!f.planName?.trim()) return void (this.formError = 'Plan name is required.');
    if (!f.inspectionTypeName) return void (this.formError = 'Select an inspection type.');
    if (!f.frequency) return void (this.formError = 'Select a frequency.');
    this.formError = '';
    this.saving = true;
    const start = f.startDate || null;
    this.plans
      .save({
        ...f,
        planName: f.planName.trim(),
        startDate: start,
        endDate: f.endDate || null,
        nextDueDate: f.nextDueDate || start,
        status: f.isActive ? 'Active' : 'Inactive'
      })
      .subscribe({
        next: (saved) => {
          this.saving = false;
          this.openNew();
          this.flash(`Plan ${saved.planCode || saved.planName} saved.`);
        },
        error: (e) => {
          this.saving = false;
          this.formError = apiErrorMessage(e);
        }
      });
  }

  // ===== Row actions =====
  toggleActive(p: InspectionPlan): void {
    this.menuId.set(null);
    const isActive = !this.isActive(p);
    this.plans.save({ ...p, isActive, status: isActive ? 'Active' : 'Inactive' }).subscribe({
      next: () => this.flash(isActive ? 'Plan activated.' : 'Plan deactivated.'),
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  askDeleteRow(p: InspectionPlan, ev: Event): void {
    ev.stopPropagation();
    this.menuId.set(p.id);
    this.confirmDeleteId.set(p.id);
  }

  askDelete(p: InspectionPlan): void {
    this.confirmDeleteId.set(p.id);
  }

  remove(p: InspectionPlan): void {
    this.confirmDeleteId.set(null);
    this.menuId.set(null);
    this.plans.remove(p.id).subscribe({
      next: () => {
        if (this.form.id === p.id) this.openNew();
        this.flash('Plan deleted.');
      },
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  export(): void {
    const rows = this.filtered().map((p) => ({
      'Plan Code': p.planCode,
      'Plan Name': p.planName,
      Type: p.inspectionTypeName,
      Category: p.category,
      Frequency: p.frequency,
      Assets: p.assetCount,
      'Next Due': p.nextDueDate ?? '',
      Inspector: p.inspectorName,
      Checklist: p.checklistName,
      'Lead Time (days)': p.leadTimeDays,
      'Auto Generate': p.autoGenerate ? 'Yes' : 'No',
      Status: this.planStatus(p)
    }));
    if (!rows.length) return this.flash('No plans to export.');
    downloadCsv(`inspection-plans-${this.today}.csv`, rows);
  }

  private flash(message: string): void {
    this.toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
