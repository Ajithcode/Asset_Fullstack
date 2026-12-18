import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ArrowRight,
  CalendarPlus,
  CalendarRange,
  ChartGantt,
  ChevronLeft,
  ChevronRight,
  CircleAlert,
  Factory,
  Forklift,
  Gauge,
  Info,
  Link2,
  RotateCcw,
  Search,
  ShieldAlert,
  Trash2,
  TriangleAlert,
  UserX,
  Users,
  Workflow,
  Wrench,
  X
} from 'lucide-angular';
import { WORK_CENTERS, workCenterRef } from '../shared/wip-reference.data';
import {
  BarStatus,
  PLAN_BARS,
  PLAN_JOBS,
  PLAN_NOW,
  PLAN_PERMITS,
  PLAN_RESOURCES,
  PlanBar,
  PlanJob,
  PlanPermit,
  PlanResource,
  WC_CAPACITY,
  WEEK_START
} from './job-planning.data';
import { rd } from '../shared/wip-dates';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type ConflictType = 'Capacity overload' | 'Double-booked resource' | 'Resource on leave' | 'Resource in maintenance' | 'Dependency violation' | 'Permit not valid';

interface Conflict {
  key: string;
  type: ConflictType;
  severity: 'High' | 'Medium';
  text: string;
  bars: string[];
  /** Module the conflicting fact comes from */
  source: string;
}

interface Placed {
  bar: PlanBar;
  left: number;
  width: number;
  lane: number;
  label: string;
}

interface GanttRow {
  key: string;
  title: string;
  sub: string;
  items: Placed[];
  lanes: number;
  overloads: { left: number; width: number; text: string }[];
}

interface LoadCell {
  day: number;
  load: number;
  cap: number;
  pct: number;
  over: boolean;
}

interface Reservation {
  key: string;
  res: PlanResource;
  bar: PlanBar;
  state: 'Reserved' | 'Double-booked' | 'On leave' | 'In maintenance';
  note: string;
}

interface DepRow {
  pred: string;
  succ: string;
  predEnd: number;
  succStart: number;
  ok: boolean;
  succBar: string;
}

interface ScheduleForm {
  job: string;
  wc: string;
  start: string;
  dur: number;
  resources: string[];
  pred: string;
  permit: string;
}

const pad = (n: number) => String(n).padStart(2, '0');
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAY_NAMES = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const [BY, BM, BD] = WEEK_START.split('-').map(Number);
const BASE = Date.UTC(BY, BM - 1, BD);

/** Hours since the start of the planning week. */
function toH(s: string): number {
  const [d, t] = s.split('T');
  const [y, m, dd] = d.split('-').map(Number);
  const [h, mi] = (t || '00:00').split(':').map(Number);
  return (Date.UTC(y, m - 1, dd, h || 0, mi || 0) - BASE) / 3_600_000;
}

function fromH(h: number): string {
  const d = new Date(BASE + h * 3_600_000);
  return `${d.getUTCFullYear()}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())}T${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}`;
}

const overlap = (a1: number, a2: number, b1: number, b2: number) => Math.max(0, Math.min(a2, b2) - Math.max(a1, b1));
const endH = (b: PlanBar) => toH(b.start) + b.dur;

/** Every conflict for a set of bars; run again whenever a bar is added, moved or removed. */
function findConflicts(bars: PlanBar[]): Conflict[] {
  const out: Conflict[] = [];
  const live = bars.filter((b) => b.status !== 'Completed');

  // Capacity overload per work center per day
  for (const wc of WORK_CENTERS) {
    const cap = WC_CAPACITY[wc.code] || 16;
    for (let d = 0; d < 7; d++) {
      const onDay = bars.filter((b) => b.workCenter === wc.code && overlap(toH(b.start), endH(b), d * 24, d * 24 + 24) > 0);
      const load = onDay.reduce((s, b) => s + overlap(toH(b.start), endH(b), d * 24, d * 24 + 24), 0);
      if (load > cap && onDay.some((b) => b.status !== 'Completed')) {
        out.push({ key: `cap-${wc.code}-${d}`, type: 'Capacity overload', severity: 'High', text: `${wc.code} on ${dayLabel(d)}: ${round(load)} h planned vs ${cap} h capacity (+${round(load - cap)} h).`, bars: onDay.map((b) => b.id), source: 'WIP capacity (BE)' });
      }
    }
  }

  // Resources: double-booking and unavailability
  for (const r of PLAN_RESOURCES) {
    const using = live.filter((b) => b.resources.includes(r.id));
    for (let i = 0; i < using.length; i++) {
      for (let j = i + 1; j < using.length; j++) {
        const a = using[i];
        const b = using[j];
        const o = overlap(toH(a.start), endH(a), toH(b.start), endH(b));
        if (o > 0) {
          out.push({ key: `dbl-${r.id}-${a.id}-${b.id}`, type: 'Double-booked resource', severity: 'High', text: `${r.name} (${r.ref}) is reserved for ${a.jobCode} and ${b.jobCode} at the same time (${round(o)} h overlap).`, bars: [a.id, b.id], source: r.kind === 'Asset' ? 'Assets' : 'People360 / HRMS' });
        }
      }
      const a = using[i];
      for (const blk of r.blocks) {
        const o = overlap(toH(a.start), endH(a), toH(blk.from), toH(blk.to));
        if (o > 0) {
          const leave = blk.reason === 'Leave';
          out.push({
            key: `blk-${r.id}-${a.id}-${blk.ref}`,
            type: leave ? 'Resource on leave' : 'Resource in maintenance',
            severity: 'High',
            text: `${r.name} (${r.ref}) is ${leave ? 'on leave' : 'in maintenance'} ${fmtShort(blk.from)} – ${fmtShort(blk.to)} (${blk.ref}) but reserved for ${a.jobCode}.`,
            bars: [a.id],
            source: leave ? 'People360 / HRMS' : 'Maintenance'
          });
        }
      }
    }
  }

  // Finish-to-start dependencies
  for (const b of live) {
    if (!b.pred) continue;
    const p = bars.find((x) => x.jobCode === b.pred);
    if (p && endH(p) > toH(b.start)) {
      out.push({ key: `dep-${b.id}`, type: 'Dependency violation', severity: 'Medium', text: `${b.jobCode} starts ${fmtShort(b.start)} but its predecessor ${p.jobCode} finishes ${fmtShort(fromH(endH(p)))}.`, bars: [p.id, b.id], source: 'WIP planning (BE)' });
    }
  }

  // Permits must cover the whole job window
  for (const b of live) {
    if (!b.permit) continue;
    const p = PLAN_PERMITS.find((x) => x.id === b.permit);
    if (!p) continue;
    if (toH(p.validFrom) > toH(b.start) || toH(p.validTo) < endH(b)) {
      out.push({ key: `ptw-${b.id}`, type: 'Permit not valid', severity: 'High', text: `${p.id} (${p.title}) is valid ${fmtShort(p.validFrom)} – ${fmtShort(p.validTo)}; ${b.jobCode} runs ${fmtShort(b.start)} – ${fmtShort(fromH(endH(b)))}.`, bars: [b.id], source: 'Permit & Compliance' });
    }
  }
  return out;
}

function round(n: number): number {
  return Math.round(n * 10) / 10;
}

function dayLabel(d: number): string {
  const dt = new Date(BASE + d * 86_400_000);
  return `${DAY_NAMES[d]} ${pad(dt.getUTCDate())}-${MONTHS[dt.getUTCMonth()]}`;
}

function fmtShort(s: string): string {
  return `${pad(Number(s.slice(8, 10)))}-${MONTHS[Number(s.slice(5, 7)) - 1]} ${s.slice(11, 16)}`;
}

@Component({
  selector: 'app-job-planning',
  standalone: true,
  imports: [NgClass, FormsModule, LucideAngularModule],
  templateUrl: './job-planning.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './job-planning.css', '../shared/wip-purple-theme.css']
})
export class JobPlanning implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    ArrowRight, CalendarPlus, CalendarRange, ChartGantt, ChevronLeft, ChevronRight, CircleAlert, Factory, Forklift, Gauge, Info, Link2, RotateCcw, Search,
    ShieldAlert, Trash2, TriangleAlert, UserX, Users, Workflow, Wrench, X
  };

  readonly workCenters = WORK_CENTERS;
  readonly jobs: PlanJob[] = PLAN_JOBS;
  readonly resources: PlanResource[] = PLAN_RESOURCES;
  readonly permits: PlanPermit[] = PLAN_PERMITS;
  readonly statuses: BarStatus[] = ['Scheduled', 'Not Started', 'In Progress', 'On Hold', 'Blocked', 'Completed'];
  readonly conflictTypes: ConflictType[] = ['Capacity overload', 'Double-booked resource', 'Resource on leave', 'Resource in maintenance', 'Dependency violation', 'Permit not valid'];
  readonly days = [0, 1, 2, 3, 4, 5, 6];
  readonly nowH = toH(PLAN_NOW);

  // ===== State =====
  readonly bars = signal<PlanBar[]>(PLAN_BARS.map((b) => ({ ...b, resources: [...b.resources] })));
  readonly view = signal<'week' | 'day'>('week');
  readonly day = signal(2);
  readonly rowMode = signal<'wc' | 'job'>('wc');
  readonly fWc = signal('');
  readonly fStatus = signal('');
  readonly fSource = signal('');
  readonly search = signal('');
  readonly selectedId = signal<string | null>(null);
  readonly conflictFilter = signal<ConflictType | ''>('');

  dialogOpen = false;
  showErrors = false;
  form: ScheduleForm = this.blankForm();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived =====

  readonly viewStart = computed(() => (this.view() === 'week' ? 0 : this.day() * 24));
  readonly viewSpan = computed(() => (this.view() === 'week' ? 168 : 24));
  readonly rangeLabel = computed(() => (this.view() === 'week' ? `${dayLabel(0)} – ${dayLabel(6)} 2026` : `${dayLabel(this.day())} 2026`));

  readonly ticks = computed(() => {
    if (this.view() === 'week') return this.days.map((d) => ({ key: 'd' + d, left: (d / 7) * 100, width: 100 / 7, label: dayLabel(d), today: Math.floor(this.nowH / 24) === d }));
    return Array.from({ length: 12 }, (_, i) => ({ key: 'h' + i, left: (i / 12) * 100, width: 100 / 12, label: `${pad(i * 2)}:00`, today: false }));
  });
  readonly gridSize = computed(() => (this.view() === 'week' ? 100 / 7 : 100 / 12) + '% 100%');
  readonly nowLeft = computed(() => {
    const p = ((this.nowH - this.viewStart()) / this.viewSpan()) * 100;
    return p >= 0 && p <= 100 ? p : -1;
  });

  readonly filteredBars = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.bars().filter((b) => {
      if (!this.siteScope.matches(wipJobSite(b.jobCode))) return false;
      const job = this.job(b.jobCode);
      return (
        (!this.fWc() || b.workCenter === this.fWc()) &&
        (!this.fStatus() || b.status === this.fStatus()) &&
        (!this.fSource() || b.source === this.fSource()) &&
        (!q || `${b.jobCode} ${job ? job.name : ''} ${b.resources.join(' ')}`.toLowerCase().includes(q))
      );
    });
  });

  readonly conflicts = computed(() => findConflicts(this.bars()));
  readonly conflictBarIds = computed(() => new Set(this.conflicts().flatMap((c) => c.bars)));
  readonly shownConflicts = computed(() => {
    const t = this.conflictFilter();
    return t ? this.conflicts().filter((c) => c.type === t) : this.conflicts();
  });
  conflictCount(t: ConflictType): number {
    return this.conflicts().filter((c) => c.type === t).length;
  }

  readonly rows = computed<GanttRow[]>(() => {
    const vs = this.viewStart();
    const span = this.viewSpan();
    const bars = this.filteredBars();
    const loads = this.loadGrid();
    const place = (list: PlanBar[]): { items: Placed[]; lanes: number } => {
      const laneEnds: number[] = [];
      const items: Placed[] = [];
      for (const b of [...list].sort((x, y) => toH(x.start) - toH(y.start))) {
        const s = toH(b.start);
        const e = s + b.dur;
        if (e <= vs || s >= vs + span) continue;
        let lane = laneEnds.findIndex((end) => end <= s);
        if (lane < 0) lane = laneEnds.length;
        laneEnds[lane] = e;
        const cs = Math.max(s, vs);
        const ce = Math.min(e, vs + span);
        items.push({ bar: b, lane, left: ((cs - vs) / span) * 100, width: Math.max(((ce - cs) / span) * 100, 0.8), label: b.jobCode });
      }
      return { items, lanes: Math.max(1, laneEnds.length) };
    };

    if (this.rowMode() === 'job') {
      const codes = [...new Set(bars.map((b) => b.jobCode))].sort();
      return codes.map((code) => {
        const j = this.job(code);
        const p = place(bars.filter((b) => b.jobCode === code));
        return { key: code, title: code, sub: j ? j.name : '', items: p.items, lanes: p.lanes, overloads: [] };
      });
    }
    return this.workCenters
      .filter((w) => !this.fWc() || w.code === this.fWc())
      .map((w) => {
        const p = place(bars.filter((b) => b.workCenter === w.code));
        const row = loads.find((l) => l.wc === w.code);
        const overloads = (row ? row.cells : [])
          .filter((c) => c.over && overlap(c.day * 24, c.day * 24 + 24, vs, vs + span) > 0)
          .map((c) => {
            const s = Math.max(c.day * 24, vs);
            const e = Math.min(c.day * 24 + 24, vs + span);
            return { left: ((s - vs) / span) * 100, width: ((e - s) / span) * 100, text: `Overloaded: ${round(c.load)} h / ${c.cap} h` };
          });
        return { key: w.code, title: w.code, sub: w.name, items: p.items, lanes: p.lanes, overloads };
      });
  });

  readonly loadGrid = computed(() =>
    this.workCenters
      .filter((w) => !this.fWc() || w.code === this.fWc())
      .map((w) => {
        const cap = WC_CAPACITY[w.code] || 16;
        const cells: LoadCell[] = this.days.map((d) => {
          const load = this.bars()
            .filter((b) => b.workCenter === w.code)
            .reduce((s, b) => s + overlap(toH(b.start), endH(b), d * 24, d * 24 + 24), 0);
          return { day: d, load, cap, pct: Math.round((load / cap) * 100), over: load > cap };
        });
        const total = cells.reduce((s, c) => s + c.load, 0);
        return { wc: w.code, name: w.name, cap, cells, util: Math.round((total / (cap * 7)) * 100) };
      })
  );

  readonly reservations = computed<Reservation[]>(() => {
    const out: Reservation[] = [];
    const bars = this.filteredBars();
    const all = this.bars();
    for (const b of bars) {
      for (const id of b.resources) {
        const r = this.resources.find((x) => x.id === id);
        if (!r) continue;
        let state: Reservation['state'] = 'Reserved';
        let note = '';
        if (b.status !== 'Completed') {
          const blk = r.blocks.find((k) => overlap(toH(b.start), endH(b), toH(k.from), toH(k.to)) > 0);
          const clash = all.find((x) => x.id !== b.id && x.status !== 'Completed' && x.resources.includes(id) && overlap(toH(b.start), endH(b), toH(x.start), endH(x)) > 0);
          if (blk) {
            state = blk.reason === 'Leave' ? 'On leave' : 'In maintenance';
            note = blk.ref;
          } else if (clash) {
            state = 'Double-booked';
            note = 'Also on ' + clash.jobCode;
          }
        }
        out.push({ key: b.id + id, res: r, bar: b, state, note });
      }
    }
    return out.sort((a, b) => a.res.id.localeCompare(b.res.id) || toH(a.bar.start) - toH(b.bar.start));
  });

  readonly deps = computed<DepRow[]>(() =>
    this.bars()
      .filter((b) => !!b.pred)
      .map((b) => {
        const p = this.bars().find((x) => x.jobCode === b.pred);
        const predEnd = p ? endH(p) : 0;
        return { pred: b.pred, succ: b.jobCode, predEnd, succStart: toH(b.start), ok: !p || predEnd <= toH(b.start), succBar: b.id };
      })
  );

  readonly selected = computed(() => {
    const id = this.selectedId();
    return id ? this.bars().find((b) => b.id === id) || null : null;
  });
  readonly selectedConflicts = computed(() => {
    const s = this.selected();
    return s ? this.conflicts().filter((c) => c.bars.includes(s.id)) : [];
  });

  readonly kpi = computed(() => {
    const week = this.bars().filter((b) => b.status !== 'Completed');
    const grid = this.loadGrid();
    const overDays = grid.reduce((s, r) => s + r.cells.filter((c) => c.over).length, 0);
    const util = grid.length ? Math.round(grid.reduce((s, r) => s + r.util, 0) / grid.length) : 0;
    const reserved = new Set(week.flatMap((b) => b.resources)).size;
    return { open: week.length, ext: this.bars().filter((b) => b.source === 'EXT').length, util, overDays, conflicts: this.conflicts().length, reserved };
  });

  // ===== Helpers for the template =====

  job(code: string): PlanJob | undefined {
    return this.jobs.find((j) => j.code === code);
  }
  jobName(code: string): string {
    const j = this.job(code);
    return j ? j.name : code;
  }
  res(id: string): PlanResource | undefined {
    return this.resources.find((r) => r.id === id);
  }
  resName(id: string): string {
    const r = this.res(id);
    return r ? r.name : id;
  }
  permit(id: string): PlanPermit | undefined {
    return this.permits.find((p) => p.id === id);
  }
  wcName(code: string): string {
    const w = workCenterRef(code);
    return w ? w.name : code;
  }
  statusClass(s: string): string {
    return 'gb--' + s.toLowerCase().replace(/\s+/g, '-');
  }
  fmt(s: string): string {
    return fmtShort(s);
  }
  fmtH(h: number): string {
    return fmtShort(fromH(h));
  }
  endOf(b: PlanBar): string {
    return fmtShort(fromH(endH(b)));
  }
  dayLabel(d: number): string {
    return dayLabel(d);
  }
  barTitle(p: Placed): string {
    const b = p.bar;
    return `${b.jobCode} – ${this.jobName(b.jobCode)}\n${b.workCenter} · ${fmtShort(b.start)} → ${this.endOf(b)} (${b.dur} h)\nStatus: ${b.status}${b.pred ? '\nAfter ' + b.pred : ''}`;
  }
  hasConflict(id: string): boolean {
    return this.conflictBarIds().has(id);
  }
  conflictIcon(t: ConflictType) {
    switch (t) {
      case 'Capacity overload':
        return Gauge;
      case 'Double-booked resource':
        return Users;
      case 'Resource on leave':
        return UserX;
      case 'Resource in maintenance':
        return Wrench;
      case 'Dependency violation':
        return Link2;
      default:
        return ShieldAlert;
    }
  }

  // ===== Actions =====

  setView(v: 'week' | 'day'): void {
    this.view.set(v);
  }
  stepDay(n: number): void {
    this.day.set(Math.min(6, Math.max(0, this.day() + n)));
  }
  openDay(d: number): void {
    this.day.set(d);
    this.view.set('day');
  }
  resetFilters(): void {
    this.fWc.set('');
    this.fStatus.set('');
    this.fSource.set('');
    this.search.set('');
  }
  select(id: string): void {
    this.selectedId.set(this.selectedId() === id ? null : id);
  }
  focusConflict(c: Conflict): void {
    this.selectedId.set(c.bars[c.bars.length - 1]);
    const b = this.bars().find((x) => x.id === c.bars[0]);
    if (b && this.view() === 'day') this.day.set(Math.min(6, Math.max(0, Math.floor(toH(b.start) / 24))));
  }

  shift(b: PlanBar, hours: number): void {
    const start = fromH(toH(b.start) + hours);
    this.bars.update((list) => list.map((x) => (x.id === b.id ? { ...x, start } : x)));
    const n = this.conflicts().filter((c) => c.bars.includes(b.id)).length;
    this.showToast(`${b.jobCode} moved to ${fmtShort(start)} – ${n ? n + ' conflict(s) remain' : 'no conflicts'}.`, n > 0);
  }

  unschedule(b: PlanBar): void {
    this.bars.update((list) => list.filter((x) => x.id !== b.id));
    this.selectedId.set(null);
    this.showToast(`${b.jobCode} removed from the schedule.`);
  }

  // ===== Schedule Job dialog =====

  private blankForm(): ScheduleForm {
    return { job: '', wc: '', start: rd('2026-11-19T14:00'), dur: 4, resources: [], pred: '', permit: '' };
  }

  openSchedule(): void {
    this.form = this.blankForm();
    this.showErrors = false;
    this.dialogOpen = true;
  }

  onJobPicked(code: string): void {
    this.form.job = code;
    const j = this.job(code);
    if (j && !this.form.wc) this.form.wc = j.workCenter;
  }

  toggleRes(id: string, on: boolean): void {
    this.form.resources = on ? [...this.form.resources, id] : this.form.resources.filter((r) => r !== id);
  }

  formValid(): boolean {
    const f = this.form;
    return !!f.job && !!f.wc && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(f.start) && f.dur > 0;
  }

  private draftBar(): PlanBar {
    const f = this.form;
    const j = this.job(f.job);
    const n = Math.max(0, ...this.bars().map((b) => Number(b.id.split('-')[1]) || 0)) + 1;
    return { id: `SB-${String(n).padStart(3, '0')}`, jobCode: f.job, workCenter: f.wc, start: f.start, dur: Number(f.dur), status: 'Scheduled', resources: [...f.resources], pred: f.pred, permit: f.permit, source: j ? j.source : 'FE' };
  }

  /** Conflicts the new bar would cause, shown before saving. */
  preview(): Conflict[] {
    if (!this.formValid()) return [];
    const d = this.draftBar();
    return findConflicts([...this.bars(), d]).filter((c) => c.bars.includes(d.id));
  }

  saveSchedule(): void {
    this.showErrors = true;
    if (!this.formValid()) return;
    const d = this.draftBar();
    const h = toH(d.start);
    if (h < 0 || h >= 168) return void this.showToast('Pick a start inside the planning week shown.', true);
    this.bars.update((list) => [...list, d]);
    this.dialogOpen = false;
    this.selectedId.set(d.id);
    if (this.view() === 'day') this.day.set(Math.floor(h / 24));
    const n = this.conflicts().filter((c) => c.bars.includes(d.id)).length;
    this.showToast(`${d.jobCode} scheduled on ${d.workCenter} from ${fmtShort(d.start)}. Conflict check: ${n ? n + ' conflict(s) found' : 'no conflicts'}.`, n > 0);
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.dialogOpen = false;
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
