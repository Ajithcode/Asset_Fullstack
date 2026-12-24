import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Ban, CalendarDays, Check, ChevronLeft, ChevronRight, CircleCheck, Clock, Copy, EllipsisVertical, LucideAngularModule, Pencil, Plus,
  Search, Star, Trash2, Umbrella, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, nextId } from '../../../kit';
import {
  APPLICABILITY_OPTIONS, BLANK_CALENDAR, CRUMB_ENGINE, CRUMB_ROOT, CalBreak, CalTabs, CalendarStore, DAY_SHORT, EngineView, MONTH_NAMES,
  WorkCalendar, calendarTabs, dayInfo, dayLabel, fmtHours, hoursLabel, hoursMinutes, monthGrid, nowStamp, serverDayInfo, shiftMinutes, stampLabel,
  timeRange, today, weekdayIdx
} from '../calendar-common';
import { targetLabel } from '../calendar-api';
import { CalEngineViews } from '../calendar-views';
import { BREAK_DAYS, INNER_TABS, InnerTab, LEGEND, PAGE_SUBTITLE, PAGE_TITLE, START_DAY, START_MONTH } from './working-calendar.data';

interface HeaderForm { name: string; scope: string; timezone: string; }
interface CreateForm { code: string; name: string; scope: string; timezone: string; copyFrom: string; }

@Component({
  selector: 'sps-calendar-working-calendar',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CalTabs, CalEngineViews],
  templateUrl: './working-calendar.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../calendar-common.css', './working-calendar.css']
})
export class WorkingCalendarPage {
  protected readonly store = inject(CalendarStore);
  private readonly toast = inject(Toast);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Working Calendar' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = calendarTabs('working');
  protected readonly innerTabs = INNER_TABS;
  protected readonly legend = LEGEND;
  protected readonly weekdays = DAY_SHORT;
  protected readonly scopes = this.store.scopes;
  protected readonly timezones = this.store.timezones;
  protected readonly applicabilityOptions = computed(() => this.store.api
    ? [...new Set([...this.cal().applicability, ...this.store.targets().map(targetLabel)])]
    : APPLICABILITY_OPTIONS);
  protected readonly breakDays = BREAK_DAYS;
  protected readonly I = { CalendarDays, Plus, Search, CircleCheck, Pencil, Copy, Ban, EllipsisVertical, Clock, ChevronLeft, ChevronRight, Check, X, Trash2 };
  protected readonly fmtHours = fmtHours;
  protected readonly shiftMinutes = shiftMinutes;
  protected readonly timeRange = timeRange;
  protected readonly hoursLabel = hoursLabel;
  protected readonly hoursMinutes = hoursMinutes;
  protected readonly dayLabel = dayLabel;
  protected readonly stampLabel = stampLabel;

  readonly view = signal<EngineView>('working');
  readonly calendars = this.store.calendars;

  // ---- calendar list ----
  readonly calSearch = signal('');
  readonly listed = computed(() => {
    const q = this.calSearch().trim().toLowerCase();
    return this.calendars().filter((c) => !q || `${c.code} ${c.name} ${c.scope}`.toLowerCase().includes(q));
  });
  readonly selectedCode = signal(this.store.api ? '' : 'CAL-001');
  readonly cal = computed(() => this.calendars().find((c) => c.code === this.selectedCode()) ?? this.calendars()[0] ?? BLANK_CALENDAR);
  readonly innerTab = signal<InnerTab>('Working Days & Hours');
  readonly menuOpen = signal(false);

  // ---- header form ----
  readonly editing = signal(false);
  readonly header = signal<HeaderForm>(this.headerOf(this.cal()));
  readonly headerTried = signal(false);

  // ---- weekly schedule ----
  readonly editDay = signal<number | null>(null);
  readonly dayDraft = signal({ start: '', end: '' });
  readonly weekTotal = computed(() => this.cal().schedule.reduce((s, d) => s + hoursMinutes(d), 0));

  // ---- month grid ----
  readonly month = signal(this.store.api ? { year: new Date().getFullYear(), month0: new Date().getMonth() } : { ...START_MONTH });
  readonly selectedDay = signal(this.store.api ? today() : START_DAY);
  readonly monthLabel = computed(() => `${MONTH_NAMES[this.month().month0]} ${this.month().year}`);
  readonly cells = computed(() => {
    return monthGrid(this.month().year, this.month().month0).map((c) => ({ ...c, ...this.infoOf(c.key) }));
  });
  readonly selectedInfo = computed(() => this.infoOf(this.selectedDay()));
  readonly selectedException = computed(() => this.cal().exceptions.find((e) => e.date === this.selectedDay()) ?? null);

  readonly kpis = computed<Kpi[]>(() => {
    const days = this.cells().filter((c) => c.inMonth);
    const count = (k: string) => days.filter((d) => d.kind === k).length;
    const workingDays = days.filter((d) => d.minutes > 0).length;
    const sub = this.monthLabel();
    return [
      { label: 'Total Working Days', value: String(workingDays), icon: CalendarDays, tone: 'purple', sub },
      { label: 'Total Working Hours', value: fmtHours(days.reduce((s, d) => s + d.minutes, 0)), icon: CalendarDays, tone: 'green', sub },
      { label: 'Non-Working Days', value: String(count('off')), icon: CalendarDays, tone: 'red', sub },
      { label: 'Holidays', value: String(count('holiday')), icon: Umbrella, tone: 'blue', sub },
      { label: 'Exception Days', value: String(count('exception')), icon: Star, tone: 'amber', sub }
    ];
  });

  // ---- breaks / applicability ----
  readonly breakForm = signal<CalBreak>({ name: '', start: '12:30', end: '13:00', days: 'Mon – Fri', paid: true });
  readonly breakTried = signal(false);
  readonly applicability = signal<string[]>([...this.cal().applicability]);
  readonly linkedShifts = computed(() => this.store.shifts().filter((s) => s.calendar === this.cal().code));

  // ---- create drawer ----
  readonly drawer = signal(false);
  readonly createForm = signal<CreateForm>(this.blankCreate());
  readonly createTried = signal(false);

  constructor() {
    this.store.load();
    if (!this.store.api) return;
    // The month's days as the server counts them, again after every change to calendars or holidays
    effect(() => {
      const id = this.cal().id;
      const { year, month0 } = this.month();
      this.store.version();
      if (!id) return;
      const grid = monthGrid(year, month0);
      untracked(() => this.store.loadDays(id, grid[0]!.key, grid[grid.length - 1]!.key));
    });
    const code = computed(() => this.cal().code);
    effect(() => { code(); untracked(() => this.applicability.set([...this.cal().applicability])); });
  }

  private infoOf(date: string) {
    const cal = this.cal();
    const day = this.store.days()[`${cal.id}|${date}`];
    return day ? serverDayInfo(day) : dayInfo(cal, date, this.store.holidays());
  }

  private headerOf(c: WorkCalendar): HeaderForm { return { name: c.name, scope: c.scope, timezone: c.timezone }; }

  private blankCreate(): CreateForm {
    if (this.store.api) {
      return { code: '', name: '', scope: 'Organization', timezone: this.store.settings().timezone, copyFrom: this.calendars().find((c) => c.isDefault)?.code ?? '' };
    }
    return { code: nextId(this.store.calendars().map((c) => c.code), 'CAL-', 3), name: '', scope: 'Organization', timezone: '(UTC+05:30) Pune, Mumbai', copyFrom: 'CAL-001' };
  }

  /** Applies a change to the selected calendar and records it in its audit history; `done` runs once it is saved */
  private updateCal(fn: (c: WorkCalendar) => WorkCalendar, auditText?: string, done?: () => void): void {
    if (this.store.api) { this.store.saveCalendar(fn(this.cal()), done); return; }
    const code = this.cal().code;
    this.calendars.set(this.calendars().map((c) => {
      if (c.code !== code) return c;
      const next = fn(c);
      return auditText ? { ...next, audit: [{ at: nowStamp(), by: 'Demo Admin', text: auditText }, ...next.audit] } : next;
    }));
    done?.();
  }

  selectCal(c: WorkCalendar): void {
    this.selectedCode.set(c.code);
    this.editing.set(false);
    this.editDay.set(null);
    this.header.set(this.headerOf(c));
    this.applicability.set([...c.applicability]);
    this.menuOpen.set(false);
  }

  // header edit
  startEdit(): void { this.header.set(this.headerOf(this.cal())); this.headerTried.set(false); this.editing.set(true); }
  patchHeader(p: Partial<HeaderForm>): void { this.header.set({ ...this.header(), ...p }); }
  cancelEdit(): void { this.header.set(this.headerOf(this.cal())); this.headerTried.set(false); this.editing.set(false); }
  saveHeader(): void {
    this.headerTried.set(true);
    const h = this.header();
    if (!h.name.trim() || !h.scope || !h.timezone) return;
    this.updateCal((c) => ({ ...c, name: h.name.trim(), scope: h.scope, timezone: h.timezone }), 'Calendar details updated', () => {
      this.editing.set(false);
      this.toast.show('Calendar saved');
    });
  }

  duplicate(): void {
    const src = this.cal();
    if (this.store.api) {
      this.store.duplicateCalendar(src, (c) => { this.selectCal(c); this.toast.show(`Calendar duplicated as ${c.code}`); });
      return;
    }
    const code = nextId(this.calendars().map((c) => c.code), 'CAL-', 3);
    const copy: WorkCalendar = {
      ...src, code, name: `${src.name} (Copy)`, isDefault: false, status: 'Active',
      schedule: src.schedule.map((d) => ({ ...d })), breaks: src.breaks.map((b) => ({ ...b })), exceptions: src.exceptions.map((e) => ({ ...e })),
      audit: [{ at: nowStamp(), by: 'Demo Admin', text: `Duplicated from ${src.code}` }]
    };
    this.calendars.set([...this.calendars(), copy]);
    this.selectCal(copy);
    this.toast.show(`Calendar duplicated as ${code}`);
  }

  toggleStatus(): void {
    const c = this.cal();
    if (c.isDefault && c.status === 'Active') { this.toast.show('The default calendar cannot be deactivated'); return; }
    const status = c.status === 'Active' ? 'Inactive' : 'Active';
    this.updateCal((x) => ({ ...x, status }), status === 'Active' ? 'Calendar activated' : 'Calendar deactivated',
      () => this.toast.show(`${c.name} ${status === 'Active' ? 'activated' : 'deactivated'}`));
  }

  setDefault(): void {
    if (this.store.api) {
      const cal = this.cal();
      this.menuOpen.set(false);
      this.store.makeDefault(cal, () => this.toast.show(`${cal.name} is now the default calendar`));
      return;
    }
    const code = this.cal().code;
    this.calendars.set(this.calendars().map((c) => ({ ...c, isDefault: c.code === code, status: c.code === code ? 'Active' : c.status })));
    this.updateCal((c) => c, 'Calendar set as default');
    this.menuOpen.set(false);
    this.toast.show(`${this.cal().name} is now the default calendar`);
  }

  deleteCal(): void {
    const c = this.cal();
    this.menuOpen.set(false);
    if (c.isDefault) { this.toast.show('The default calendar cannot be deleted'); return; }
    if (this.store.api) {
      this.store.deleteCalendar(c, () => { this.selectCal(this.cal()); this.toast.show(`${c.name} deleted`); });
      return;
    }
    this.calendars.set(this.calendars().filter((x) => x.code !== c.code));
    const first = this.calendars()[0]; if (first) { this.selectCal(first); }
    this.toast.show(`${c.name} deleted`);
  }

  // weekly schedule
  toggleWorking(i: number, e: Event): void {
    const d = this.cal().schedule[i]!;
    if (this.store.api) (e.target as HTMLInputElement).checked = d.working;  // follows once the server has saved it
    this.updateCal((c) => ({ ...c, schedule: c.schedule.map((s, idx) => (idx === i ? { ...s, working: !s.working } : s)) }), `${d.day} set to ${d.working ? 'non-working' : 'working'}`);
    if (this.editDay() === i) this.editDay.set(null);
  }

  startDayEdit(i: number): void {
    const d = this.cal().schedule[i]!;
    this.dayDraft.set({ start: d.start, end: d.end });
    this.editDay.set(i);
  }

  saveDay(i: number): void {
    const { start, end } = this.dayDraft();
    if (!start || !end) { this.toast.show('Enter both start and end times'); return; }
    const d = this.cal().schedule[i]!;
    this.updateCal((c) => ({ ...c, schedule: c.schedule.map((s, idx) => (idx === i ? { ...s, start, end } : s)) }), `${d.day} hours changed to ${timeRange(start, end)}`, () => {
      this.editDay.set(null);
      this.toast.show(`${d.day}: ${timeRange(start, end)} (${fmtHours(shiftMinutes(start, end))})`);
    });
  }

  patchDraft(p: Partial<{ start: string; end: string }>): void { this.dayDraft.set({ ...this.dayDraft(), ...p }); }

  // month grid
  shiftMonth(delta: number): void {
    const { year, month0 } = this.month();
    const d = new Date(year, month0 + delta, 1);
    this.month.set({ year: d.getFullYear(), month0: d.getMonth() });
  }

  pickDay(key: string, inMonth: boolean): void {
    this.selectedDay.set(key);
    if (!inMonth) { const [y, m] = key.split('-').map(Number); this.month.set({ year: y!, month0: m! - 1 }); }
  }

  /** Marks the selected day as a special (non-working) day, or removes its exception */
  toggleException(): void {
    const date = this.selectedDay();
    if (this.selectedException()) {
      this.updateCal((c) => ({ ...c, exceptions: c.exceptions.filter((e) => e.date !== date) }), `Exception removed for ${dayLabel(date)}`,
        () => this.toast.show('Exception day removed'));
    } else {
      const s = this.cal().schedule[weekdayIdx(date)]!;
      this.updateCal((c) => ({ ...c, exceptions: [...c.exceptions, { date, name: 'Special Day', working: false, start: s.start, end: s.end }] }), `Exception added for ${dayLabel(date)}`,
        () => this.toast.show(`${dayLabel(date)} marked as an exception day`));
    }
  }

  removeException(date: string): void {
    this.updateCal((c) => ({ ...c, exceptions: c.exceptions.filter((e) => e.date !== date) }), `Exception removed for ${dayLabel(date)}`,
      () => this.toast.show('Exception day removed'));
  }

  // breaks
  patchBreak(p: Partial<CalBreak>): void { this.breakForm.set({ ...this.breakForm(), ...p }); }
  addBreak(): void {
    this.breakTried.set(true);
    const b = this.breakForm();
    if (!b.name.trim() || !b.start || !b.end) return;
    this.updateCal((c) => ({ ...c, breaks: [...c.breaks, { ...b, name: b.name.trim() }] }), `Break "${b.name.trim()}" added`, () => {
      this.breakForm.set({ name: '', start: '12:30', end: '13:00', days: 'Mon – Fri', paid: true });
      this.breakTried.set(false);
      this.toast.show('Break added');
    });
  }
  removeBreak(i: number): void {
    const b = this.cal().breaks[i]!;
    this.updateCal((c) => ({ ...c, breaks: c.breaks.filter((_, idx) => idx !== i) }), `Break "${b.name}" removed`);
  }

  // applicability
  toggleApplicability(o: string): void {
    const cur = this.applicability();
    this.applicability.set(cur.includes(o) ? cur.filter((x) => x !== o) : [...cur, o]);
  }
  saveApplicability(): void {
    if (!this.applicability().length) { this.toast.show('Select at least one site or department'); return; }
    this.updateCal((c) => ({ ...c, applicability: [...this.applicability()] }), 'Applicability updated',
      () => this.toast.show('Applicability saved'));
  }

  // create drawer
  openCreate(): void { this.createForm.set(this.blankCreate()); this.createTried.set(false); this.drawer.set(true); this.previewCode(); }
  resetCreate(): void { const { code } = this.createForm(); this.createForm.set({ ...this.blankCreate(), code }); this.createTried.set(false); }
  /** The code the server will give the calendar */
  private previewCode(): void { if (this.store.api) this.store.nextCode((code) => this.patchCreate({ code })); }
  patchCreate(p: Partial<CreateForm>): void { this.createForm.set({ ...this.createForm(), ...p }); }
  createErrors(): Record<string, string> {
    const f = this.createForm();
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Calendar name is required';
    else if (this.calendars().some((c) => c.name.toLowerCase() === f.name.trim().toLowerCase())) e['name'] = 'A calendar with this name already exists';
    if (!f.scope) e['scope'] = 'Select a scope';
    if (!f.timezone) e['timezone'] = 'Select a time zone';
    return e;
  }
  create(): void {
    this.createTried.set(true);
    if (Object.keys(this.createErrors()).length) return;
    const f = this.createForm();
    if (this.store.api) {
      this.store.createCalendar({ ...f, name: f.name.trim() }, (c) => {
        this.selectCal(c);
        this.drawer.set(false);
        this.toast.show(`Working calendar ${c.code} created`);
      });
      return;
    }
    const src = this.calendars().find((c) => c.code === f.copyFrom) ?? this.calendars()[0]!;
    const cal: WorkCalendar = {
      code: f.code, name: f.name.trim(), isDefault: false, status: 'Active', scope: f.scope, timezone: f.timezone,
      schedule: src.schedule.map((d) => ({ ...d })), breaks: src.breaks.map((b) => ({ ...b })), exceptions: [], applicability: [],
      audit: [{ at: nowStamp(), by: 'Demo Admin', text: `Calendar created (schedule copied from ${src.name})` }]
    };
    this.calendars.set([...this.calendars(), cal]);
    this.selectCal(cal);
    this.drawer.set(false);
    this.toast.show(`Working calendar ${cal.code} created`);
  }
}
