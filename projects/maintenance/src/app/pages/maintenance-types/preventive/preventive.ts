import { Component, computed, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { FormsModule } from '@angular/forms';
import {
  Box, Calculator, Calendar, CalendarDays, ChevronLeft, ChevronRight, Circle, CircleCheck, ClipboardList, Coins, Eye, EyeOff, Info,
  Layers, List, LucideAngularModule, Plus, Save, Settings, Trash2, Upload, X
} from 'lucide-angular';
import { Crumb, MkPageHead, MkToast, Toast, inr, dateLabel, num, sumBy, toneOf } from '../../../kit';
import { TypeBasicInfo, TypeForm, typeFormMissing } from './type-form';
import {
  APPLICABLE_ASSETS, ASSET_POOL, EST_LABOR_HOURS, FREQUENCIES, HistoryEntry, LABOR_RATE, METER_PARAMETERS, NOTIFICATIONS, NotificationRule,
  PM_ASSIGNMENT, PM_FORM, PM_HISTORY, PM_TRIGGER, PmAsset, SERIES_START, SPARES, SUPERVISORS, SpareLine, TASK_TEMPLATES, TEAMS, TECHNICIANS,
  TODAY, TaskTemplate
} from './preventive.data';

type Tab = 'general' | 'scheduling' | 'tasks' | 'resources' | 'assignment' | 'notifications' | 'linked' | 'history';
type OccurrenceState = 'Completed' | 'Scheduled' | 'Upcoming';

interface Occurrence {
  date: Date;
  label: string;
  state: OccurrenceState;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

function parseDate(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y!, m! - 1, d!);
}

@Component({
  selector: 'mnt-preventive',
  standalone: true,
  imports: [FormsModule, TypeRecords, LucideAngularModule, MkPageHead, MkToast, TypeBasicInfo],
  templateUrl: './preventive.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './preventive.css']
})
export class PreventivePage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();

  readonly crumbs: Crumb[] = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Maintenance Types', link: '/maintenance/maintenance-types' },
    { label: 'Preventive (Time/Meter)' }
  ];
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'general', label: 'General' },
    { id: 'scheduling', label: 'Scheduling' },
    { id: 'tasks', label: 'Tasks / Checklist' },
    { id: 'resources', label: 'Resources & Spares' },
    { id: 'assignment', label: 'Assignment' },
    { id: 'notifications', label: 'Notifications' },
    { id: 'linked', label: 'Linked Assets' },
    { id: 'history', label: 'History' }
  ];
  readonly frequencies = FREQUENCIES;
  readonly meterParameters = METER_PARAMETERS;
  readonly teams = TEAMS;
  readonly technicians = TECHNICIANS;
  readonly supervisors = SUPERVISORS;
  readonly laborRate = LABOR_RATE;
  readonly today = parseDate(TODAY);

  readonly tab = signal<Tab>('general');
  form: TypeForm = { ...PM_FORM };
  readonly submitted = signal(false);

  // Trigger method
  readonly timeBased = signal(PM_TRIGGER.timeBased);
  readonly frequencyMonths = signal(PM_TRIGGER.frequencyMonths);
  readonly meterBased = signal(PM_TRIGGER.meterBased);
  readonly meterParameter = signal(PM_TRIGGER.meterParameter);
  readonly interval = signal(PM_TRIGGER.interval);

  // Applicable assets
  readonly assets = signal<PmAsset[]>([...APPLICABLE_ASSETS]);
  readonly selectedIds = signal<string[]>([]);
  readonly drawer = signal<'add' | 'bulk' | null>(null);
  readonly pickerSearch = signal('');
  readonly pickerIds = signal<string[]>([]);
  readonly bulkText = signal('');
  readonly drawerError = signal('');

  // Scheduling preview
  readonly previewYear = signal(this.today.getFullYear());
  readonly view = signal<'calendar' | 'list'>('calendar');

  // Template, tasks, cost, assignment, notifications, history
  readonly templates = signal<TaskTemplate[]>(TASK_TEMPLATES.map((t) => ({ ...t, tasks: [...t.tasks] })));
  readonly useTemplate = signal(true);
  readonly templateName = signal(TASK_TEMPLATES[0]!.name);
  readonly showTemplate = signal(false);
  readonly extraTasks = signal<string[]>([]);
  readonly newTask = signal('');
  readonly laborHours = signal(EST_LABOR_HOURS);
  readonly spares = signal<SpareLine[]>(SPARES.map((s) => ({ ...s })));
  readonly newSpare = signal<SpareLine>({ part: '', code: '', qty: 1, unitCost: 0 });
  readonly spareError = signal(false);
  assignment = { ...PM_ASSIGNMENT };
  readonly notifications = signal<NotificationRule[]>(NOTIFICATIONS.map((n) => ({ ...n })));
  readonly history = signal<HistoryEntry[]>([...PM_HISTORY]);

  readonly unit = computed(() => this.meterParameters.find((p) => p.name === this.meterParameter())?.unit ?? '');
  readonly currentReading = computed(() => this.assets()[0]?.reading ?? 0);
  readonly noTrigger = computed(() => !this.timeBased() && !this.meterBased());
  readonly intervalInvalid = computed(() => this.meterBased() && !(this.interval() > 0));

  /** Every occurrence of the time-based series from its start to the end of the preview year */
  private readonly series = computed(() => {
    const start = parseDate(SERIES_START);
    const end = new Date(Math.max(this.previewYear(), this.today.getFullYear() + 1), 11, 31);
    const step = this.frequencyMonths();
    const dates: Date[] = [];
    for (let k = 0; ; k++) {
      const d = new Date(start.getFullYear(), start.getMonth() + k * step, start.getDate());
      if (d > end) break;
      dates.push(d);
    }
    return dates;
  });

  readonly nextDue = computed(() => this.series().find((d) => d > this.today) ?? null);

  readonly occurrences = computed<Occurrence[]>(() => {
    const next = this.nextDue();
    const months = this.frequencyMonths();
    return this.series()
      .filter((d) => d.getFullYear() === this.previewYear())
      .map((d) => ({
        date: d,
        label: months === 3 ? `Q${Math.floor(d.getMonth() / 3) + 1}` : months === 6 ? `H${d.getMonth() < 6 ? 1 : 2}` : months === 12 ? 'Annual' : MONTHS[d.getMonth()]!,
        state: d <= this.today ? 'Completed' : next && d.getTime() === next.getTime() ? 'Scheduled' : 'Upcoming'
      }));
  });

  readonly upcoming = computed(() => this.series().filter((d) => d > this.today).slice(0, 6));

  /** Meter reading at which the lead asset triggers next */
  readonly nextMeterTrigger = computed(() => this.nextTriggerFor(this.currentReading()));

  readonly pickerOptions = computed(() => {
    const taken = new Set(this.assets().map((a) => a.id));
    const q = this.pickerSearch().trim().toLowerCase();
    return ASSET_POOL.filter((a) => !taken.has(a.id) && (!q || `${a.id} ${a.name} ${a.location}`.toLowerCase().includes(q)));
  });

  readonly allSelected = computed(() => this.assets().length > 0 && this.selectedIds().length === this.assets().length);

  readonly template = computed(() => this.templates().find((t) => t.name === this.templateName()) ?? null);
  readonly taskList = computed(() => [...(this.useTemplate() ? this.template()?.tasks ?? [] : []), ...this.extraTasks()]);

  readonly enabledCount = computed(() => this.notifications().filter((n) => n.enabled).length);

  readonly laborCost = computed(() => (this.laborHours() || 0) * LABOR_RATE);
  readonly sparesCost = computed(() => sumBy(this.spares(), (s) => s.qty * s.unitCost));
  readonly totalCost = computed(() => this.laborCost() + this.sparesCost());

  readonly inr = inr;
  readonly num = num;
  readonly toneOf = toneOf;
  readonly dateLabel = dateLabel;

  readonly icons = {
    Save, Layers, X, ClipboardList, Settings, Info, Calendar, CalendarDays, ChevronLeft, ChevronRight, CircleCheck, Circle, List, Plus, Upload,
    Trash2, Box, Eye, EyeOff, Coins, Calculator
  };

  /** Next meter threshold above a reading */
  nextTriggerFor(reading: number): number {
    const step = this.interval();
    return step > 0 ? (Math.floor(reading / step) + 1) * step : 0;
  }

  addDays(d: Date, days: number): Date {
    return new Date(d.getFullYear(), d.getMonth(), d.getDate() + days);
  }

  // ===== Applicable assets =====
  toggleRow(id: string): void {
    this.selectedIds.update((ids) => (ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]));
  }

  toggleAll(): void {
    this.selectedIds.set(this.allSelected() ? [] : this.assets().map((a) => a.id));
  }

  removeSelected(): void {
    const ids = this.selectedIds();
    if (!ids.length) return;
    this.assets.update((list) => list.filter((a) => !ids.includes(a.id)));
    this.selectedIds.set([]);
    this.toast.show(`${ids.length} asset${ids.length > 1 ? 's' : ''} removed`);
  }

  openDrawer(kind: 'add' | 'bulk'): void {
    this.pickerSearch.set('');
    this.pickerIds.set([]);
    this.bulkText.set('');
    this.drawerError.set('');
    this.drawer.set(kind);
  }

  togglePick(id: string): void {
    this.pickerIds.update((ids) => (ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]));
  }

  addPicked(): void {
    const ids = this.pickerIds();
    if (!ids.length) {
      this.drawerError.set('Select at least one asset');
      return;
    }
    this.assets.update((list) => [...list, ...ASSET_POOL.filter((a) => ids.includes(a.id))]);
    this.drawer.set(null);
    this.toast.show(`${ids.length} asset${ids.length > 1 ? 's' : ''} added`);
  }

  addBulk(): void {
    const ids = [...new Set(this.bulkText().split(/[\s,;]+/).map((s) => s.trim().toUpperCase()).filter(Boolean))];
    if (!ids.length) {
      this.drawerError.set('Enter at least one asset ID');
      return;
    }
    const taken = new Set(this.assets().map((a) => a.id));
    const found = ASSET_POOL.filter((a) => ids.includes(a.id) && !taken.has(a.id));
    const unknown = ids.filter((id) => !ASSET_POOL.some((a) => a.id === id));
    if (!found.length) {
      this.drawerError.set(unknown.length ? `Unknown asset ID: ${unknown.join(', ')}` : 'These assets are already applicable');
      return;
    }
    this.assets.update((list) => [...list, ...found]);
    this.drawer.set(null);
    this.toast.show(`${found.length} asset${found.length > 1 ? 's' : ''} added` + (unknown.length ? ` · not found: ${unknown.join(', ')}` : ''));
  }

  // ===== Scheduling preview =====
  shiftYear(delta: number): void {
    this.previewYear.update((y) => y + delta);
  }

  // ===== Tasks =====
  addTask(): void {
    const text = this.newTask().trim();
    if (!text) return;
    this.extraTasks.update((t) => [...t, text]);
    this.newTask.set('');
  }

  removeExtraTask(i: number): void {
    this.extraTasks.update((t) => t.filter((_, k) => k !== i));
  }

  // ===== Spares =====
  updateSpare(i: number, field: 'qty' | 'unitCost', value: number): void {
    this.spares.update((list) => list.map((s, k) => (k === i ? { ...s, [field]: Math.max(0, Number(value) || 0) } : s)));
  }

  patchNewSpare(patch: Partial<SpareLine>): void {
    this.newSpare.update((s) => ({ ...s, ...patch }));
  }

  addSpare(): void {
    const s = this.newSpare();
    if (!s.part.trim() || !(s.qty > 0)) {
      this.spareError.set(true);
      return;
    }
    this.spares.update((list) => [...list, { ...s, part: s.part.trim(), code: s.code.trim() || '—' }]);
    this.newSpare.set({ part: '', code: '', qty: 1, unitCost: 0 });
    this.spareError.set(false);
  }

  removeSpare(i: number): void {
    this.spares.update((list) => list.filter((_, k) => k !== i));
  }

  toggleNotification(i: number): void {
    this.notifications.update((list) => list.map((n, k) => (k === i ? { ...n, enabled: !n.enabled } : n)));
  }

  // ===== Header actions =====
  private validate(): boolean {
    this.submitted.set(true);
    const problems = [...typeFormMissing(this.form)];
    if (this.noTrigger()) problems.push('a trigger method');
    if (this.intervalInvalid()) problems.push('meter interval');
    if (!this.assets().length) problems.push('at least one asset');
    if (problems.length) {
      this.tab.set('general');
      this.toast.show(`Please complete: ${problems.join(', ')}`);
      return false;
    }
    return true;
  }

  private log(title: string, detail: string): void {
    this.history.update((h) => [{ date: dateLabel(), title, detail, by: 'Demo Admin' }, ...h]);
  }

  save(): void {
    if (!this.validate()) return;
    this.log('Maintenance type updated', `${this.form.name} saved with ${this.assets().length} applicable assets`);
    this.toast.show(`${this.form.code} – ${this.form.name} saved`);
  }

  saveAsTemplate(): void {
    if (!this.validate()) return;
    const name = `${this.form.name} (Template)`;
    const tasks = this.taskList();
    this.templates.update((list) => [...list.filter((t) => t.name !== name), { name, tasks }]);
    this.useTemplate.set(true);
    this.templateName.set(name);
    this.extraTasks.set([]);
    this.log('Template created', `${name} with ${tasks.length} tasks`);
    this.toast.show(`Saved and created template "${name}"`);
  }

  cancel(): void {
    this.form = { ...PM_FORM };
    this.submitted.set(false);
    this.timeBased.set(PM_TRIGGER.timeBased);
    this.frequencyMonths.set(PM_TRIGGER.frequencyMonths);
    this.meterBased.set(PM_TRIGGER.meterBased);
    this.meterParameter.set(PM_TRIGGER.meterParameter);
    this.interval.set(PM_TRIGGER.interval);
    this.assets.set([...APPLICABLE_ASSETS]);
    this.selectedIds.set([]);
    this.previewYear.set(this.today.getFullYear());
    this.view.set('calendar');
    this.templates.set(TASK_TEMPLATES.map((t) => ({ ...t, tasks: [...t.tasks] })));
    this.useTemplate.set(true);
    this.templateName.set(TASK_TEMPLATES[0]!.name);
    this.showTemplate.set(false);
    this.extraTasks.set([]);
    this.laborHours.set(EST_LABOR_HOURS);
    this.spares.set(SPARES.map((s) => ({ ...s })));
    this.assignment = { ...PM_ASSIGNMENT };
    this.notifications.set(NOTIFICATIONS.map((n) => ({ ...n })));
    this.history.set([...PM_HISTORY]);
    this.toast.show('Changes discarded');
  }
}
