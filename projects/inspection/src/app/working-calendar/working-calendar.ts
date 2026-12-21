import { TimeZoneSelect, pushToast } from 'shared-ui';
import { Component, OnInit, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, ArrowRight, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Clock, Flag, Info, MoonStar, Pencil,
  Plus, Settings, Trash2, TreePalm, Upload, X
} from 'lucide-angular';
import { InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { CalendarException, Inspection, WorkingCalendar } from '../shared/inspection.models';
import { fmtDate, isoDay } from '../shared/insp-utils';
import { EXCEPTION_TYPES, WEEK_DAYS, dayName, exceptionOn, isWeekendDay, isWorkingDay, parseDay, reschedule } from './calendar-utils';

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const SHORT_DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
export const HOLIDAY_CATEGORIES = ['Public', 'Religious', 'National'];

interface Cell {
  key: string;
  date: number;
  inMonth: boolean;
  today: boolean;
  weekend: boolean;
  holiday: boolean;
  other: boolean;
  label: string;
}

interface HolidayForm {
  index: number | null;
  date: string;
  description: string;
  type: string;
  category: string;
  fullDay: boolean;
  start: string;
  end: string;
}

interface ScheduleDraft {
  name: string;
  days: string[];
  start: string;
  end: string;
  breakStart: string;
  breakEnd: string;
  appliesTo: string;
}

interface RulesDraft {
  siteName: string;
  timezone: string;
  effectiveFrom: string;
  nonWorkingDayRule: string;
  dueDateCalculation: string;
  slaCalendar: string;
  skipHolidays: boolean;
  respectInspectorShift: boolean;
  allowManualOverride: boolean;
}

interface Affected {
  inspection: Inspection;
  due: string;
  moved: string;
  reason: string;
}

function times(range: string): [string, string] {
  const [a, b] = (range || '').split(/\s*[–-]\s*/);
  return [a?.trim() ?? '', b?.trim() ?? ''];
}

@Component({
  selector: 'app-insp-working-calendar',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './working-calendar.html',
  styleUrls: ['../shared/insp-page.css', './working-calendar.css']
})
export class WorkingCalendarPage implements OnInit {
  readonly icons = {
    ArrowRight, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Clock, Flag, Info, MoonStar, Pencil, Plus, Settings,
    Trash2, TreePalm, Upload, X
  };
  readonly api = inject(InspectionApi);
  readonly store = this.api.calendars;
  readonly fmtDate = fmtDate;
  readonly weekDays = WEEK_DAYS;
  readonly shortDays = SHORT_DAYS;
  readonly dows = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
  readonly categories = HOLIDAY_CATEGORIES;
  readonly exceptionTypes = EXCEPTION_TYPES;
  readonly timezones = ['Asia/Kolkata', 'Asia/Singapore', 'Europe/London', 'UTC'];
  readonly rules = ['Move to next working day', 'Move to previous working day', 'Keep date'];
  readonly dueCalcs = ['Working days', 'Calendar days'];

  readonly tab = signal<'calendar' | 'holidays' | 'schedule'>('calendar');
  readonly selectedId = signal<string | null>(null);
  readonly year = signal(new Date().getFullYear());
  readonly month = signal(new Date().getMonth());
  readonly picked = signal(isoDay(new Date()));
  readonly toast = signal<string | null>(null);
  readonly showAffected = signal(false);

  form: HolidayForm | null = null;
  schedule: ScheduleDraft | null = null;
  rulesForm: RulesDraft | null = null;
  confirmDelete: number | null = null;
  saving = false;

  readonly cal = computed(() => this.store.items().find((c) => c.id === this.selectedId()) ?? null);
  readonly sites = computed(() =>
    [...new Set([...this.store.items().map((c) => c.siteName), ...this.api.inspections.items().map((i) => i.siteName)].filter(Boolean))].sort()
  );
  readonly appliesOptions = computed(() => ['All Inspections', ...this.api.types.items().map((t) => t.inspectionTypeName)]);

  readonly holidays = computed(() => {
    const c = this.cal();
    const y = String(this.year());
    return (c?.exceptions ?? [])
      .map((ex, index) => ({ ex, index }))
      .filter((r) => r.ex.date.startsWith(y))
      .sort((a, b) => a.ex.date.localeCompare(b.ex.date));
  });

  readonly cells = computed<Cell[]>(() => {
    const c = this.cal();
    const y = this.year();
    const m = this.month();
    const first = new Date(y, m, 1);
    const start = new Date(first);
    start.setDate(1 - first.getDay());
    const total = Math.ceil((first.getDay() + new Date(y, m + 1, 0).getDate()) / 7) * 7;
    const today = isoDay(new Date());
    const out: Cell[] = [];
    for (let i = 0; i < total; i++) {
      const d = new Date(start);
      d.setDate(start.getDate() + i);
      const key = isoDay(d);
      const ex = c ? exceptionOn(c, key) : undefined;
      out.push({
        key,
        date: d.getDate(),
        inMonth: d.getMonth() === m,
        today: key === today,
        weekend: c ? isWeekendDay(c, d) : false,
        holiday: ex?.type === 'Holiday',
        other: !!ex && ex.type !== 'Holiday',
        label: ex?.description ?? ''
      });
    }
    return out;
  });

  readonly pickedInfo = computed(() => {
    const c = this.cal();
    const key = this.picked();
    if (!c) return '';
    const d = parseDay(key);
    const ex = exceptionOn(c, key);
    const status = ex ? `${ex.description} (${ex.type.toLowerCase()})` : isWorkingDay(c, d) ? 'Working day' : 'Non-working day';
    return `${fmtDate(key)} · ${status}`;
  });

  readonly affected = computed<Affected[]>(() => {
    const d = this.cal();
    if (!d) return [];
    const today = isoDay(new Date());
    return this.api.inspections
      .items()
      .filter((i) => !!i.dueDate && i.dueDate.slice(0, 10) >= today)
      .filter((i) => i.status !== 'Completed' && i.status !== 'Cancelled')
      .filter((i) => !d.siteName || !i.siteName || i.siteName === d.siteName)
      .filter((i) => !isWorkingDay(d, parseDay(i.dueDate!)))
      .sort((a, b) => a.dueDate!.localeCompare(b.dueDate!))
      .map((i) => {
        const due = parseDay(i.dueDate!);
        const ex = exceptionOn(d, isoDay(due));
        return {
          inspection: i,
          due: fmtDate(isoDay(due)),
          moved: fmtDate(isoDay(reschedule(d, due))),
          reason: ex ? `${ex.description} (${ex.type.toLowerCase()})` : `${dayName(due)} is a non-working day`
        };
      });
  });

  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    effect(() => {
      const first = this.store.items()[0];
      if (first && this.selectedId() === null) this.selectedId.set(first.id);
    });
  }

  ngOnInit(): void {
    this.store.load();
    this.api.inspections.load();
    this.api.types.load();
  }

  // ===== Calendar navigation =====
  monthLabel(): string {
    return `${MONTHS[this.month()]} ${this.year()}`;
  }

  monthOptions(): { value: string; label: string }[] {
    const out: { value: string; label: string }[] = [];
    const y0 = new Date().getFullYear();
    for (let y = y0 - 1; y <= y0 + 2; y++) for (let m = 0; m < 12; m++) out.push({ value: `${y}-${m}`, label: `${MONTHS[m]} ${y}` });
    return out;
  }

  monthKey(): string {
    return `${this.year()}-${this.month()}`;
  }

  pickMonth(value: string): void {
    const [y, m] = value.split('-').map(Number);
    this.year.set(y!);
    this.month.set(m!);
  }

  move(step: number): void {
    const d = new Date(this.year(), this.month() + step, 1);
    this.year.set(d.getFullYear());
    this.month.set(d.getMonth());
  }

  goToday(): void {
    const t = new Date();
    this.year.set(t.getFullYear());
    this.month.set(t.getMonth());
    this.picked.set(isoDay(t));
  }

  pick(c: Cell): void {
    this.picked.set(c.key);
    if (!c.inMonth) {
      const d = parseDay(c.key);
      this.year.set(d.getFullYear());
      this.month.set(d.getMonth());
    }
  }

  switchTo(id: string): void {
    this.selectedId.set(id);
    this.schedule = null;
    this.confirmDelete = null;
  }

  // ===== Holidays =====
  typeLabel(ex: CalendarException): string {
    return ex.type === 'Holiday' ? ex.category || 'Public' : ex.type;
  }

  typePill(ex: CalendarException): string {
    const t = this.typeLabel(ex);
    if (t === 'Public') return 'tp tp--public';
    if (t === 'Religious') return 'tp tp--religious';
    if (t === 'National') return 'tp tp--national';
    return t === 'Site exception' ? 'tp tp--religious' : 'tp tp--public';
  }

  isReligious(ex: CalendarException): boolean {
    return this.typeLabel(ex) === 'Religious';
  }

  isNational(ex: CalendarException): boolean {
    return this.typeLabel(ex) === 'National';
  }

  openHoliday(index: number | null = null): void {
    const c = this.cal();
    if (!c) return;
    const ex = index !== null ? c.exceptions[index] : undefined;
    const t = ex && ex.duration !== 'Full day' ? times(ex.duration) : ['', ''];
    this.form = {
      index,
      date: ex ? ex.date.slice(0, 10) : this.picked(),
      description: ex?.description ?? '',
      type: ex?.type ?? 'Holiday',
      category: ex?.category ?? 'Public',
      fullDay: !ex || ex.duration === 'Full day',
      start: t[0] || '08:00',
      end: t[1] || '17:00'
    };
  }

  saveHoliday(): void {
    const f = this.form;
    if (!f || !f.date || !f.description.trim()) return;
    const ex: CalendarException = {
      date: f.date,
      description: f.description.trim(),
      duration: f.fullDay ? 'Full day' : `${f.start} – ${f.end}`,
      type: f.type,
      ...(f.type === 'Holiday' ? { category: f.category } : {})
    };
    const index = f.index;
    this.persist((c) => {
      if (index !== null) c.exceptions[index] = ex;
      else c.exceptions.push(ex);
    }, index === null ? 'Holiday added.' : 'Holiday updated.');
    this.form = null;
    const d = parseDay(f.date);
    this.year.set(d.getFullYear());
    this.month.set(d.getMonth());
    this.picked.set(f.date);
  }

  deleteHoliday(index: number): void {
    this.confirmDelete = null;
    this.persist((c) => c.exceptions.splice(index, 1), 'Holiday removed.');
  }

  importHolidays(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file || !this.cal()) return;
    file.text().then((text) => {
      const found: CalendarException[] = [];
      const have = new Set((this.cal()?.exceptions ?? []).filter((e) => e.type === 'Holiday').map((e) => e.date.slice(0, 10)));
      for (const line of text.split(/\r?\n/)) {
        const [rawDate, ...rest] = line.split(',');
        const date = this.toIsoDate((rawDate ?? '').replace(/"/g, '').trim());
        if (!date || have.has(date)) continue;
        have.add(date);
        found.push({ date, description: rest.join(',').replace(/"/g, '').trim() || 'Holiday', duration: 'Full day', type: 'Holiday', category: 'Public' });
      }
      if (!found.length) return this.flash('No new holidays found in the file.');
      this.persist((c) => c.exceptions.push(...found), `Imported ${found.length} holiday${found.length === 1 ? '' : 's'}.`);
    });
  }

  private toIsoDate(raw: string): string | null {
    let m = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(raw);
    if (m) return isoDay(new Date(+m[1]!, +m[2]! - 1, +m[3]!));
    m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(raw);
    if (m) return isoDay(new Date(+m[3]!, +m[2]! - 1, +m[1]!));
    return null;
  }

  breakOf(c: WorkingCalendar): [string, string] {
    return times(c.breakPeriod);
  }

  // ===== Working schedule =====
  startSchedule(): void {
    const c = this.cal();
    if (!c) return;
    const open = c.workingWeek.find((w) => w.working);
    const [bs, be] = times(c.breakPeriod);
    this.schedule = {
      name: c.calendarName,
      days: c.workingWeek.filter((w) => w.working).map((w) => w.day),
      start: open?.start || '08:00',
      end: open?.end || '17:00',
      breakStart: bs,
      breakEnd: be,
      appliesTo: c.appliesTo || 'All Inspections'
    };
  }

  setSchedule(): void {
    this.tab.set('schedule');
    if (!this.schedule) this.startSchedule();
  }

  isDay(day: string): boolean {
    return !!this.schedule?.days.includes(day);
  }

  toggleDay(day: string, on: boolean): void {
    const s = this.schedule;
    if (!s) return;
    s.days = on ? [...s.days, day] : s.days.filter((d) => d !== day);
  }

  saveSchedule(): void {
    const s = this.schedule;
    if (!s) return;
    if (!s.name.trim()) return this.flash('Schedule name is required.');
    if (!s.days.length) return this.flash('Select at least one working day.');
    if (s.start >= s.end) return this.flash('Working hours: "To" must be after "From".');
    this.persist((c) => {
      c.calendarName = s.name.trim();
      c.workingWeek = WEEK_DAYS.map((day) => {
        const working = s.days.includes(day);
        return { day, working, start: working ? s.start : '', end: working ? s.end : '' };
      });
      c.breakPeriod = s.breakStart && s.breakEnd ? `${s.breakStart} - ${s.breakEnd}` : '';
      c.appliesTo = s.appliesTo;
    }, 'Working schedule saved.');
    this.schedule = null;
  }

  newSchedule(): void {
    const base = this.cal();
    const name = `New Working Schedule ${this.store.items().length + 1}`;
    const rec = {
      calendarName: name,
      siteName: base?.siteName ?? '',
      timezone: base?.timezone ?? 'Asia/Kolkata',
      effectiveFrom: isoDay(new Date()),
      workingWeek: WEEK_DAYS.map((day, i) => ({ day, working: i < 5, start: i < 5 ? '08:00' : '', end: i < 5 ? '17:00' : '' })),
      breakPeriod: '12:30 - 13:30',
      exceptions: [],
      nonWorkingDayRule: 'Move to next working day',
      dueDateCalculation: 'Working days',
      slaCalendar: 'Use this calendar',
      skipHolidays: true,
      respectInspectorShift: true,
      allowManualOverride: true,
      assignedPlans: 0,
      assignedInspectors: 0,
      assignedSites: 0,
      appliesTo: 'All Inspections',
      isActive: true
    } as unknown as Partial<WorkingCalendar>;
    this.store.save(rec).subscribe({
      next: (saved) => {
        this.selectedId.set(saved.id);
        this.tab.set('schedule');
        this.startSchedule();
        this.flash('New schedule created. Set its working days and hours.');
      },
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  // ===== Scheduling rules (Settings) =====
  openSettings(): void {
    const c = this.cal();
    if (!c) return;
    this.rulesForm = {
      siteName: c.siteName,
      timezone: c.timezone,
      effectiveFrom: c.effectiveFrom ? c.effectiveFrom.slice(0, 10) : '',
      nonWorkingDayRule: c.nonWorkingDayRule,
      dueDateCalculation: c.dueDateCalculation,
      slaCalendar: c.slaCalendar,
      skipHolidays: c.skipHolidays,
      respectInspectorShift: c.respectInspectorShift,
      allowManualOverride: c.allowManualOverride
    };
  }

  slaOptions(): string[] {
    const c = this.cal();
    return ['Use this calendar', ...this.store.items().filter((x) => x.id !== c?.id).map((x) => x.calendarName)];
  }

  saveSettings(): void {
    const r = this.rulesForm;
    if (!r) return;
    this.persist((c) => Object.assign(c, { ...r, effectiveFrom: r.effectiveFrom || null }), 'Scheduling settings saved.');
    this.rulesForm = null;
  }

  // ===== shared =====
  private persist(mutate: (c: WorkingCalendar) => void, ok: string): void {
    const c = this.cal();
    if (!c || this.saving) return;
    const copy = structuredClone(c);
    mutate(copy);
    this.saving = true;
    this.store.save(copy).subscribe({
      next: () => {
        this.saving = false;
        this.flash(ok);
      },
      error: (e) => {
        this.saving = false;
        this.flash(apiErrorMessage(e));
      }
    });
  }

  flash(msg: string): void {
    this.toast.set(msg);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3500);
  }
}
