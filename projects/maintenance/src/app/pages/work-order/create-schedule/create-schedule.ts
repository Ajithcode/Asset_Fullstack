import { Component, ElementRef, computed, effect, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { ApiAssets } from '../../../shared/api-assets';
import { CatalogAsset } from '../../../shared/asset-catalog';
import { day, today, woStatus } from '../../../shared/derive';
import { MaintenanceApi, apiErrorMessage, nextCode } from '../../../shared/maintenance-api';
import { WorkOrder } from '../../../shared/maintenance.models';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  AirVent, CalendarCheck, CalendarDays, ChartColumn, Check, ChevronLeft, ChevronRight, CircleCheck, CirclePlay, CircleX, ClipboardList, Clock, Cog,
  Copy, FileText, Flag, Info, Layers, ListChecks, LucideAngularModule, LucideIconData, MapPin, Paperclip, Plus, Repeat, Save, Send, ShieldCheck,
  Snowflake, Trash2, TriangleAlert, UserRound, Users, Wallet, Workflow, Wrench, X, Zap, Activity, Package
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, Tone, inr, dateTimeLabel, hm, nextId, num, sumBy, toneOf } from '../../../kit';
import {
  APPROVAL_STATES, APPROVERS, ASSETS, AssetInfo, BLANK_DRAFT, CAL_EVENTS, CAL_HOURS, CATEGORIES, CalEvent, CalMode, Closure, CreatedWo, DraftWo,
  FINAL_STATUSES, KPI_BASE, PART_CATALOG, PRIORITIES, PartRow, RECURRENCES, RECUR_UNITS, RISK_LEVELS, SAFETY_ITEMS, SEED_CLOSURE, SEED_DRAFT,
  SEED_PARTS, SEED_TASKS, SERVICES, SOURCES, STATUSES, STEPS, TEAMS, TECHNICIANS, TaskRow, VENDORS, View, WORK_TYPES, WO_TYPES
} from './create-schedule.data';

/** A block drawn in the calendar's day column */
interface CalBlock {
  ev: CalEvent;
  draft: boolean;
  top: number;
  height: number;
  span: string;
}

const HOUR_PX = 40;
const DAY_START = CAL_HOURS[0]!;
const DAY_END = CAL_HOURS[CAL_HOURS.length - 1]! + 1;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

const pad = (n: number) => String(n).padStart(2, '0');
/** Date → 'YYYY-MM-DDTHH:mm' (local time, the format of datetime-local inputs) */
const toLocal = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
const parse = (s: string): Date | null => {
  if (!s) return null;
  const d = new Date(s);
  return Number.isNaN(d.getTime()) ? null : d;
};
const sameDay = (a: Date, b: Date) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
const dayKey = (d: Date) => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`;
const addDays = (d: Date, n: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
const monday = (d: Date) => addDays(d, -((d.getDay() + 6) % 7));
const shortDate = (d: Date) => `${pad(d.getDate())} ${MONTHS[d.getMonth()]} ${d.getFullYear()}`;
const clone = <T>(v: T): T => JSON.parse(JSON.stringify(v)) as T;
const isoOrNull = (local: string) => {
  const d = parse(local);
  return d ? d.toISOString() : null;
};
/** Api mode: a registered asset (Asset service) in the shape the asset card shows; fields the list does not carry show '—'. */
const toAssetInfo = (a: CatalogAsset): AssetInfo => ({
  id: a.tag, code: a.tag, name: `${a.name} (${a.tag})`, type: a.type || '—', model: a.model || '—', serial: a.serial || '—', manufacturer: a.manufacturer || '—',
  warranty: '—', condition: '—', health: 0, location: [a.site, a.building, a.area].filter(Boolean).join(' › '), runtime: '—', lastMaintenance: '—',
  lastMaintenanceNote: '', nextPm: '—', icon: 'ahu'
});
/** Page WO type → Maintenance service workType / category. */
const API_TYPE: Record<string, { workType: string; category: string }> = {
  'Corrective (Breakdown)': { workType: 'Corrective', category: 'Breakdown' },
  Preventive: { workType: 'Preventive', category: 'Routine' },
  Predictive: { workType: 'Predictive', category: 'Routine' },
  Inspection: { workType: 'Inspection', category: 'Statutory' },
  Emergency: { workType: 'Corrective', category: 'Emergency' }
};
const BLANK_CLOSURE: Closure = { notes: '', actualStart: '', actualEnd: '', finalStatus: 'Completed', attachment: '', approval: 'Pending' };

@Component({
  selector: 'mnt-create-schedule',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast],
  templateUrl: './create-schedule.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './create-schedule.css']
})
export class CreateSchedulePage {
  private readonly toast = inject(Toast);
  private readonly router = inject(Router);
  private readonly host = inject(ElementRef<HTMLElement>);

  constructor() {
    if (!this.apiMode) return;
    this.api.workOrders.load();
    this.apiAssets.ensureLoaded();
    // Number the first draft once the existing work orders are known
    effect(() => {
      if (this.api.workOrders.loaded() && !this.draft().no) this.draft.update((d) => ({ ...d, no: this.nextNo(), createdAt: `${today()}` }));
    });
  }

  readonly crumbs = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Work Order', link: '/maintenance/work-order' },
    { label: 'Create Work Order' }
  ];

  // Option lists
  readonly steps = STEPS;
  readonly woTypes = WO_TYPES;
  readonly priorities = PRIORITIES;
  readonly categories = CATEGORIES;
  readonly statuses = STATUSES;
  readonly sources = SOURCES;
  readonly workTypes = WORK_TYPES;
  readonly services = SERVICES;
  readonly teams = TEAMS;
  readonly vendors = VENDORS;
  readonly recurrences = RECURRENCES;
  readonly recurUnits = RECUR_UNITS;
  readonly riskLevels = RISK_LEVELS;
  readonly safetyItems = SAFETY_ITEMS;
  readonly approvers = APPROVERS;
  readonly finalStatuses = FINAL_STATUSES;
  readonly approvalStates = APPROVAL_STATES;
  /** Api mode: work orders are read from and created in the Maintenance service (/api/work-orders). */
  protected readonly apiMode = !isMockMode();
  private readonly api = inject(MaintenanceApi);
  private readonly apiAssets = inject(ApiAssets);
  /** Mock mode: the sample register; api mode: the Asset service's registered assets. */
  private readonly assetList = computed<AssetInfo[]>(() => (this.apiMode ? this.apiAssets.items().map(toAssetInfo) : ASSETS));
  get assets(): AssetInfo[] {
    return this.assetList();
  }
  readonly technicians = TECHNICIANS;
  readonly partCatalog = PART_CATALOG;
  readonly calHours = CAL_HOURS;
  readonly hourPx = HOUR_PX;

  // ===== Page state =====
  readonly view = signal<View>('wo');
  readonly activeStep = signal(1);
  readonly highlight = signal('');

  /** The draft work order; both views read and write this one signal */
  readonly draft = signal<DraftWo>(this.apiMode ? { ...clone(BLANK_DRAFT), no: '', createdAt: '' } : clone(SEED_DRAFT));
  readonly tasks = signal<TaskRow[]>(this.apiMode ? [] : clone(SEED_TASKS));
  readonly parts = signal<PartRow[]>(this.apiMode ? [] : clone(SEED_PARTS));
  readonly closure = signal<Closure>(clone(this.apiMode ? BLANK_CLOSURE : SEED_CLOSURE));
  readonly created = signal<CreatedWo[]>([]);
  /** Snapshot restored by Cancel (seed values, or the last saved draft) */
  private saved = { draft: clone(this.draft()), tasks: clone(this.tasks()), parts: clone(this.parts()), closure: clone(this.closure()) };
  readonly saving = signal(false);

  readonly submitted = signal(false);
  readonly newTask = signal<{ task: string; type: TaskRow['type']; hours: number }>({ task: '', type: 'Task', hours: 1 });
  readonly newTaskError = signal('');
  readonly newPart = signal<{ code: string; qty: number }>({ code: PART_CATALOG[2]!.code, qty: 1 });
  readonly showTaskForm = signal(false);
  readonly showPartForm = signal(false);
  readonly addTech = signal('');

  // ===== Derived values =====
  readonly asset = computed<AssetInfo | null>(() => this.assetList().find((a) => a.id === this.draft().assetId) ?? null);
  readonly durationHours = computed(() => {
    const s = parse(this.draft().plannedStart);
    const e = parse(this.draft().plannedEnd);
    return s && e && e > s ? (e.getTime() - s.getTime()) / 3_600_000 : 0;
  });
  readonly partsTotal = computed(() => sumBy(this.parts(), (p) => p.qty * p.unitCost));
  readonly laborCost = computed(() => this.durationHours() * this.draft().laborRate);
  readonly estTotal = computed(() => this.laborCost() + this.partsTotal() + this.draft().toolsCost + this.draft().vendorFee);
  readonly taskHours = computed(() => sumBy(this.tasks(), (t) => t.hours));
  readonly tasksDone = computed(() => this.tasks().filter((t) => t.done).length);
  readonly actualHours = computed(() => {
    const s = parse(this.closure().actualStart);
    const e = parse(this.closure().actualEnd);
    return s && e && e > s ? (e.getTime() - s.getTime()) / 3_600_000 : 0;
  });
  readonly assignedLabel = computed(() => {
    const d = this.draft();
    if (!d.technician) return '–';
    return d.additional.length ? `${d.technician} (Lead) + ${d.additional.length}` : `${d.technician} (Lead)`;
  });
  readonly crew = computed(() => {
    const d = this.draft();
    return [d.technician, ...d.additional].filter(Boolean).map((n) => TECHNICIANS.find((t) => t.name === n)).filter((t): t is (typeof TECHNICIANS)[number] => !!t);
  });
  readonly freeTechs = computed(() => TECHNICIANS.filter((t) => t.name !== this.draft().technician && !this.draft().additional.includes(t.name)));

  /** Required-field messages keyed by field name */
  readonly errors = computed(() => {
    const d = this.draft();
    const e: Record<string, string> = {};
    const req = (k: keyof DraftWo, label: string) => { if (!String(d[k] ?? '').trim()) e[k] = `${label} is required`; };
    req('no', 'Work order no.');
    req('title', 'Title');
    req('type', 'WO type');
    req('priority', 'Priority');
    req('category', 'Category');
    req('status', 'Status');
    req('location', 'Location');
    req('description', 'Description');
    req('assetId', 'Asset');
    req('workType', 'Work type');
    req('service', 'Service / task');
    req('team', 'Assigned team');
    req('technician', 'Technician');
    req('plannedStart', 'Planned start');
    req('plannedEnd', 'Planned end');
    if (!e['plannedStart'] && !e['plannedEnd'] && this.durationHours() <= 0) e['plannedEnd'] = 'Planned end must be after planned start';
    return e;
  });
  readonly errorCount = computed(() => Object.keys(this.errors()).length);

  readonly kpis = computed<Kpi[]>(() => {
    if (this.apiMode) {
      const all = this.api.workOrders.items();
      const by = (st: string) => all.filter((w) => w.status === st).length;
      const done = all.filter((w) => w.status === 'Completed' || w.status === 'Closed');
      const onTime = done.filter((w) => { const due = day(w.dueDate ?? w.scheduledDate); const end = day(w.actualEndDate); return !due || (!!end && end <= due); }).length;
      return [
        { label: 'Total Work Orders', value: num(all.length), icon: ClipboardList, tone: 'purple' },
        { label: 'Open', value: num(by('Open')), icon: Wrench, tone: 'blue' },
        { label: 'Scheduled', value: num(by('Scheduled')), icon: CalendarDays, tone: 'green' },
        { label: 'In Progress', value: num(by('In Progress')), icon: CirclePlay, tone: 'amber' },
        { label: 'Completed', value: num(done.length), icon: CircleCheck, tone: 'green' },
        { label: 'Overdue', value: num(all.filter((w) => w.status !== 'Closed' && woStatus(w) === 'Overdue').length), icon: CircleX, tone: 'red' },
        { label: 'On-Time Closure', value: done.length ? `${Math.round((onTime / done.length) * 100)}%` : '—', icon: ChartColumn, tone: 'blue' }
      ];
    }
    const n = this.created().length;
    return [
      { label: 'Total Work Orders', value: num(KPI_BASE.total + n), icon: ClipboardList, tone: 'purple' },
      { label: 'Open', value: num(KPI_BASE.open), icon: Wrench, tone: 'blue' },
      { label: 'Scheduled', value: num(KPI_BASE.scheduled + n), icon: CalendarDays, tone: 'green' },
      { label: 'In Progress', value: num(KPI_BASE.inProgress), icon: CirclePlay, tone: 'amber' },
      { label: 'Completed', value: num(KPI_BASE.completed), icon: CircleCheck, tone: 'green' },
      { label: 'Overdue', value: num(KPI_BASE.overdue), icon: CircleX, tone: 'red' },
      { label: 'On-Time Closure', value: `${KPI_BASE.onTime}%`, icon: ChartColumn, tone: 'blue' }
    ];
  });

  /** Workflow / Timeline of the draft, driven by its status */
  readonly workflow = computed(() => {
    const d = this.draft();
    const reached = { Draft: 0, Open: 0, Scheduled: 1, 'In Progress': 2, 'On Hold': 2 }[d.status] ?? 0;
    const labels = ['Work Order Created', 'Scheduled', 'In Progress', 'Work Completed', 'Pending Approval', 'Closed'];
    const times = [d.createdAt, d.scheduledAt];
    return labels.map((label, i) => ({ label, done: i <= reached, current: i === reached + 1, time: i <= reached ? times[i] ?? '' : '' }));
  });

  // ===== Calendar =====
  readonly calMode = signal<CalMode>('Week');
  readonly cursor = signal<Date>(parse(SEED_DRAFT.plannedStart) ?? new Date());

  readonly calDays = computed(() => {
    const c = this.cursor();
    if (this.calMode() === 'Day') return [c];
    const m = monday(c);
    return Array.from({ length: 7 }, (_, i) => addDays(m, i));
  });
  readonly calLabel = computed(() => {
    const c = this.cursor();
    if (this.calMode() === 'Month') return `${MONTHS[c.getMonth()]} ${c.getFullYear()}`;
    if (this.calMode() === 'Day') return `${WEEKDAYS[c.getDay()]}, ${shortDate(c)}`;
    const days = this.calDays();
    const a = days[0]!;
    const b = days[6]!;
    return `${pad(a.getDate())} ${MONTHS[a.getMonth()]} – ${pad(b.getDate())} ${MONTHS[b.getMonth()]} ${b.getFullYear()}`;
  });
  /** Seed events, work orders created this session and the draft (marked) */
  readonly calEvents = computed<{ ev: CalEvent; draft: boolean }[]>(() => {
    const d = this.draft();
    const list = this.apiMode
      ? this.api.workOrders
          .items()
          .filter((w) => w.plannedStartDate && w.plannedEndDate)
          .map((w) => ({ ev: { no: w.workOrderId, title: w.title, start: toLocal(new Date(w.plannedStartDate!)), end: toLocal(new Date(w.plannedEndDate!)), tone: (w.workType === 'Preventive' ? 'blue' : 'green') as CalEvent['tone'] }, draft: false }))
      : CAL_EVENTS.map((ev) => ({ ev, draft: false }));
    if (!this.apiMode) for (const w of this.created()) list.push({ ev: { no: w.no, title: w.title, start: w.plannedStart, end: w.plannedEnd, tone: 'amber' }, draft: false });
    if (this.durationHours() > 0) list.push({ ev: { no: d.no, title: d.title || 'New work order', start: d.plannedStart, end: d.plannedEnd, tone: 'purple' }, draft: true });
    return list;
  });
  /** Blocks per visible day, keyed by dayKey */
  readonly calBlocks = computed(() => {
    const out = new Map<string, CalBlock[]>();
    for (const day of this.calDays()) {
      const from = new Date(day.getFullYear(), day.getMonth(), day.getDate(), DAY_START);
      const to = new Date(day.getFullYear(), day.getMonth(), day.getDate(), DAY_END);
      const blocks: CalBlock[] = [];
      for (const { ev, draft } of this.calEvents()) {
        const s = parse(ev.start);
        const e = parse(ev.end);
        if (!s || !e) continue;
        const a = s > from ? s : from;
        const b = e < to ? e : to;
        if (b <= a) continue;
        blocks.push({
          ev, draft,
          top: ((a.getTime() - from.getTime()) / 3_600_000) * HOUR_PX,
          height: Math.max(((b.getTime() - a.getTime()) / 3_600_000) * HOUR_PX, 22),
          span: `${pad(s.getHours())}:${pad(s.getMinutes())} – ${pad(e.getHours())}:${pad(e.getMinutes())}`
        });
      }
      out.set(dayKey(day), blocks);
    }
    return out;
  });
  /** Month grid: weeks (Mon–Sun) covering the cursor's month */
  readonly monthWeeks = computed(() => {
    const c = this.cursor();
    const first = new Date(c.getFullYear(), c.getMonth(), 1);
    let d = monday(first);
    const weeks: Date[][] = [];
    while (weeks.length < 6 && (weeks.length === 0 || d.getMonth() === c.getMonth())) {
      weeks.push(Array.from({ length: 7 }, (_, i) => addDays(d, i)));
      d = addDays(d, 7);
    }
    return weeks;
  });

  // ===== Template helpers =====
  readonly inr = inr;
  readonly num = num;
  readonly hm = hm;
  readonly weekday = (d: Date) => WEEKDAYS[d.getDay()];
  readonly dayLabel = (d: Date) => `${pad(d.getDate())} ${MONTHS[d.getMonth()]}`;
  readonly dayKey = dayKey;
  readonly hourLabel = (h: number) => `${pad(h)}:00`;
  readonly isToday = (d: Date) => sameDay(d, new Date());
  tone(s: string): Tone { return s === 'Draft' ? 'grey' : toneOf(s); }
  err(k: string): string { return this.submitted() ? this.errors()[k] ?? '' : ''; }
  dt(s: string): string {
    const d = parse(s);
    return d ? `${shortDate(d)} ${pad(d.getHours())}:${pad(d.getMinutes())}` : '–';
  }
  datePart(s: string): string { return s ? s.slice(0, 10) : ''; }
  timePart(s: string): string { return s ? s.slice(11, 16) : ''; }
  techLabel(name: string): string {
    const t = TECHNICIANS.find((x) => x.name === name);
    return t ? `${t.name} (${t.empId})` : name;
  }
  assetIcon(a: AssetInfo | null): LucideIconData {
    return a?.icon === 'chiller' ? Snowflake : a?.icon === 'pump' ? Cog : a?.icon === 'generator' ? Zap : AirVent;
  }
  eventsOn(day: Date): { ev: CalEvent; draft: boolean }[] {
    return this.calEvents().filter(({ ev }) => {
      const s = parse(ev.start);
      return !!s && sameDay(s, day);
    });
  }

  // ===== Draft editing =====
  set<K extends keyof DraftWo>(key: K, value: DraftWo[K]): void {
    this.draft.update((d) => ({ ...d, [key]: value }));
  }
  setNum(key: 'laborRate' | 'toolsCost' | 'vendorFee' | 'recurEvery', value: number | string): void {
    this.set(key, Math.max(0, Number(value) || 0));
  }
  /** Date / time inputs of design 2 edit one part of a 'YYYY-MM-DDTHH:mm' value */
  setDatePart(key: 'plannedStart' | 'plannedEnd', date: string): void {
    this.set(key, date ? `${date}T${this.timePart(this.draft()[key]) || '09:00'}` : '');
  }
  setTimePart(key: 'plannedStart' | 'plannedEnd', time: string): void {
    const date = this.datePart(this.draft()[key]);
    if (date && time) this.set(key, `${date}T${time}`);
  }
  setAsset(id: string): void {
    const a = this.assetList().find((x) => x.id === id);
    this.draft.update((d) => ({ ...d, assetId: id, location: a ? a.location : d.location }));
  }
  toggleIn(key: 'safety' | 'approvals' | 'additional', item: string): void {
    const list = this.draft()[key];
    this.set(key, list.includes(item) ? list.filter((x) => x !== item) : [...list, item]);
  }
  addAdditional(name: string): void {
    if (name) this.toggleIn('additional', name);
    this.addTech.set('');
  }
  setClosure<K extends keyof Closure>(key: K, value: Closure[K]): void {
    this.closure.update((c) => ({ ...c, [key]: value }));
  }
  onAttachment(input: HTMLInputElement): void {
    const f = input.files?.[0];
    if (f) this.setClosure('attachment', f.name);
    input.value = '';
  }
  copyNo(): void {
    navigator.clipboard?.writeText(this.draft().no).catch(() => undefined);
    this.toast.show(`${this.draft().no} copied`);
  }

  // ===== Tasks / parts mini tables =====
  toggleTask(id: number): void {
    this.tasks.update((rows) => rows.map((t) => (t.id === id ? { ...t, done: !t.done } : t)));
  }
  removeTask(id: number): void {
    this.tasks.update((rows) => rows.filter((t) => t.id !== id));
  }
  patchNewTask(patch: Partial<{ task: string; type: TaskRow['type']; hours: number }>): void {
    this.newTask.update((t) => ({ ...t, ...patch }));
  }
  addTask(): void {
    const t = this.newTask();
    if (!t.task.trim()) { this.newTaskError.set('Task / activity is required'); return; }
    if (!(t.hours > 0)) { this.newTaskError.set('Est. time must be more than 0'); return; }
    const id = this.tasks().reduce((m, r) => Math.max(m, r.id), 0) + 1;
    this.tasks.update((rows) => [...rows, { id, task: t.task.trim(), type: t.type, hours: Number(t.hours), done: false }]);
    this.newTask.set({ task: '', type: 'Task', hours: 1 });
    this.newTaskError.set('');
    this.showTaskForm.set(false);
  }
  patchNewPart(patch: Partial<{ code: string; qty: number }>): void {
    this.newPart.update((p) => ({ ...p, ...patch }));
  }
  addPart(): void {
    const { code, qty } = this.newPart();
    const item = PART_CATALOG.find((p) => p.code === code);
    const q = Math.max(1, Math.round(Number(qty) || 1));
    if (!item) return;
    this.parts.update((rows) => rows.some((r) => r.code === code)
      ? rows.map((r) => (r.code === code ? { ...r, qty: r.qty + q } : r))
      : [...rows, { ...item, qty: q }]);
    this.newPart.update((p) => ({ ...p, qty: 1 }));
    this.showPartForm.set(false);
  }
  setPartQty(code: string, qty: number | string): void {
    const q = Math.max(1, Math.round(Number(qty) || 1));
    this.parts.update((rows) => rows.map((r) => (r.code === code ? { ...r, qty: q } : r)));
  }
  removePart(code: string): void {
    this.parts.update((rows) => rows.filter((r) => r.code !== code));
  }

  // ===== Stepper =====
  goStep(step: (typeof STEPS)[number]): void {
    this.activeStep.set(step.no);
    this.view.set('wo');
    this.highlight.set(step.section);
    setTimeout(() => {
      (this.host.nativeElement as HTMLElement).querySelector(`#${step.section}`)?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    });
    setTimeout(() => { if (this.highlight() === step.section) this.highlight.set(''); }, 1800);
  }

  // ===== Calendar =====
  setCalMode(m: CalMode): void { this.calMode.set(m); }
  shift(dir: 1 | -1): void {
    const c = this.cursor();
    const m = this.calMode();
    this.cursor.set(m === 'Month' ? new Date(c.getFullYear(), c.getMonth() + dir, 1) : addDays(c, m === 'Week' ? 7 * dir : dir));
  }
  goToDraft(): void {
    const s = parse(this.draft().plannedStart);
    if (s) this.cursor.set(s);
  }
  openDay(day: Date): void {
    this.cursor.set(day);
    this.calMode.set('Day');
  }
  /** Clicking an empty slot moves the draft's planned start there, keeping its duration */
  pickSlot(day: Date, hour: number): void {
    const dur = this.durationHours() || 8;
    const start = new Date(day.getFullYear(), day.getMonth(), day.getDate(), hour);
    const end = new Date(start.getTime() + dur * 3_600_000);
    this.draft.update((d) => ({ ...d, plannedStart: toLocal(start), plannedEnd: toLocal(end) }));
    this.toast.show(`Planned start set to ${this.dt(toLocal(start))}`);
  }

  // ===== Header actions =====
  back(): void {
    this.router.navigate(['/maintenance']);
  }
  saveDraft(): void {
    if (!this.draft().title.trim()) {
      this.submitted.set(true);
      this.toast.show('Enter a title before saving the draft');
      return;
    }
    this.saved = { draft: clone(this.draft()), tasks: clone(this.tasks()), parts: clone(this.parts()), closure: clone(this.closure()) };
    this.toast.show(`${this.draft().no} saved as draft`);
  }
  cancel(): void {
    this.draft.set(clone(this.saved.draft));
    this.tasks.set(clone(this.saved.tasks));
    this.parts.set(clone(this.saved.parts));
    this.closure.set(clone(this.saved.closure));
    this.submitted.set(false);
    this.toast.show('Changes discarded');
  }
  /** Create & Schedule / Create & Approve: validate, record the WO, then start a new draft */
  create(mode: 'schedule' | 'approve'): void {
    this.submitted.set(true);
    if (this.errorCount()) {
      this.toast.show(`Please complete the required fields (${this.errorCount()} missing)`);
      return;
    }
    if (this.apiMode) return this.createInApi(mode);
    const d = this.draft();
    const at = dateTimeLabel();
    const wo: CreatedWo = {
      no: d.no, title: d.title, asset: this.asset()?.code ?? d.assetId, priority: d.priority,
      status: mode === 'approve' ? 'Approved' : 'Scheduled', plannedStart: d.plannedStart, plannedEnd: d.plannedEnd, cost: this.estTotal(), at
    };
    this.created.update((list) => [wo, ...list]);
    this.toast.show(`${wo.no} created and ${mode === 'approve' ? 'approved' : 'scheduled'}`);
    this.startNew();
  }
  /** Api mode: POST /api/work-orders with the draft, tasks, parts and crew; the saved order joins the shared list. */
  private createInApi(mode: 'schedule' | 'approve'): void {
    const d = this.draft();
    const taken = this.api.workOrders.items().map((w) => w.workOrderId);
    const no = d.no.trim() && !taken.includes(d.no.trim()) ? d.no.trim() : this.nextNo();
    const type = API_TYPE[d.type] ?? { workType: 'Corrective', category: 'Routine' };
    const hours = this.durationHours();
    const crew = [d.technician, ...d.additional].filter(Boolean);
    const notes = [
      `Discipline: ${d.category}`, d.workType && `Work type: ${d.workType}`, d.service && `Service: ${d.service}`,
      d.recurrence !== 'No Recurrence' && `Recurrence: every ${d.recurEvery} ${d.recurUnit} until ${d.recurEnd || 'open'}`,
      d.safety.length && `Safety: ${d.safety.join(', ')}`, `Risk: ${d.risk}`, d.approvals.length && `Approvals: ${d.approvals.join(', ')}`,
      mode === 'approve' && 'Approved on creation'
    ].filter(Boolean).join('\n');
    const body: Partial<WorkOrder> = {
      workOrderId: no,
      title: d.title.trim(),
      assetId: d.assetId,
      assetName: this.asset()?.name.replace(/ \([^)]*\)$/, '') ?? d.assetId,
      workType: type.workType,
      category: type.category,
      priority: d.priority,
      status: d.status === 'Draft' ? 'Scheduled' : d.status,
      source: d.source,
      site: d.location || null,
      dueDate: isoOrNull(d.dueBy),
      scheduledDate: isoOrNull(d.plannedStart),
      plannedStartDate: isoOrNull(d.plannedStart),
      plannedEndDate: isoOrNull(d.plannedEnd),
      estimatedHours: hours > 0 ? Math.round(hours * 100) / 100 : null,
      assignedTechnician: d.technician || null,
      team: d.team || null,
      vendor: d.vendor && d.vendor !== 'None' ? d.vendor : null,
      description: d.description.trim() || null,
      notes,
      progress: 0,
      tasks: this.tasks().map((t) => ({ title: t.task, isDone: t.done })),
      parts: this.parts().map((p) => ({ partNumber: p.code, partName: p.description, quantity: p.qty, unitCost: p.unitCost })),
      labour: crew.map((name) => ({ technician: name, role: TECHNICIANS.find((t) => t.name === name)?.role ?? null, hours: hours > 0 ? hours : 0, hourlyRate: d.laborRate })),
      additionalCost: (d.toolsCost || 0) + (d.vendorFee || 0)
    };
    this.saving.set(true);
    this.api.workOrders.save(body).subscribe({
      next: (saved) => {
        this.saving.set(false);
        this.toast.show(`${saved.workOrderId} created and ${mode === 'approve' ? 'approved' : 'scheduled'}`);
        this.startNew();
      },
      error: (e: unknown) => {
        this.saving.set(false);
        this.toast.show(apiErrorMessage(e));
      }
    });
  }
  /** Next WO-YYYY-NNN number after the work orders in the Maintenance service. */
  private nextNo(): string {
    return nextCode('WO', this.api.workOrders.items().map((w) => w.workOrderId));
  }
  private startNew(): void {
    const no = this.apiMode ? this.nextNo() : nextId([this.draft().no, ...this.created().map((w) => w.no)], 'WO-', 4);
    const draft: DraftWo = { ...clone(BLANK_DRAFT), no, createdAt: `${dateTimeLabel()} by Demo Admin` };
    this.draft.set(draft);
    this.tasks.set([]);
    this.parts.set([]);
    this.closure.set({ notes: '', actualStart: '', actualEnd: '', finalStatus: 'Completed', attachment: '', approval: 'Pending' });
    this.saved = { draft: clone(draft), tasks: [], parts: [], closure: clone(this.closure()) };
    this.submitted.set(false);
    this.activeStep.set(1);
  }

  // Icons
  protected readonly ClipboardList = ClipboardList;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Save = Save;
  protected readonly CalendarCheck = CalendarCheck;
  protected readonly CalendarDays = CalendarDays;
  protected readonly Check = Check;
  protected readonly Flag = Flag;
  protected readonly MapPin = MapPin;
  protected readonly Clock = Clock;
  protected readonly Users = Users;
  protected readonly UserRound = UserRound;
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly Info = Info;
  protected readonly Layers = Layers;
  protected readonly FileText = FileText;
  protected readonly ShieldCheck = ShieldCheck;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly Activity = Activity;
  protected readonly Copy = Copy;
  protected readonly Repeat = Repeat;
  protected readonly Workflow = Workflow;
  protected readonly Package = Package;
  protected readonly Wallet = Wallet;
  protected readonly Wrench = Wrench;
  protected readonly X = X;
  protected readonly Send = Send;
  protected readonly Paperclip = Paperclip;
  protected readonly ListChecks = ListChecks;
  protected readonly CircleCheck = CircleCheck;
  protected readonly Cog = Cog;
}
