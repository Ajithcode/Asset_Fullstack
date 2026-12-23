import { HttpClient } from '@angular/common/http';
import { Component, Injectable, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CalendarCheck, CalendarCog, CalendarDays, Calendar, LucideAngularModule, LucideIconData, Timer, TriangleAlert } from 'lucide-angular';
import { Observable, Subscription, catchError, concatMap, finalize, forkJoin, from, last, map, of } from 'rxjs';
import { environment, isMockMode } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { platformApi, platformError } from '../../shared/platform-api';
import {
  ApiAssignment, ApiCalendar, ApiDay, ApiHolidayDetail, ApiHolidayRow, ApiSettings, ApiShiftRow, ApiTarget, applicableToApi, assignmentFromApi, browserZone,
  calendarFromApi, calendarToApi, holidayAudit, holidayFromApi, settingsFromApi, settingsToApi, shiftFromApi, shiftToApi, spansOf
} from './calendar-api';
import {
  ASSIGNMENTS, CALENDARS, COUNTRIES, CalAssignment, CalSettings, DAYS, HOLIDAYS, Holiday, HolidayStatus, SCOPES, SETTINGS, SHIFTS, Shift, TIMEZONES, WorkCalendar, YEARS
} from './calendar-common.data';

export * from './calendar-common.data';

export const CRUMB_ROOT = { label: 'Shared Platform Services', link: '/platform-services' };
export const CRUMB_ENGINE = { label: 'Calendar Engine', link: '/platform-services/calendar-engine' };

export type EngineView = 'working' | 'holiday' | 'shift' | 'exceptions' | 'assignments' | 'settings';

export interface CalTab { key: EngineView; label: string; icon: LucideIconData; link?: string; }

const ALL_TABS: CalTab[] = [
  { key: 'working', label: 'Working Calendar', icon: CalendarDays, link: '/platform-services/calendar-engine/working-calendar' },
  { key: 'holiday', label: 'Holiday Calendar', icon: Calendar, link: '/platform-services/calendar-engine/holiday-calendar' },
  { key: 'shift', label: 'Shift Calendar', icon: Timer },
  { key: 'exceptions', label: 'Exception Days', icon: TriangleAlert },
  { key: 'assignments', label: 'Calendar Assignments', icon: CalendarCheck },
  { key: 'settings', label: 'Calendar Settings', icon: CalendarCog }
];

/** Engine tabs for a page: its own tab switches back in-page, the sibling page tab is a router link */
export function calendarTabs(own: 'working' | 'holiday'): CalTab[] {
  return ALL_TABS.map((t) => (t.key === own ? { ...t, link: undefined } : t));
}

@Component({
  selector: 'cal-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', './calendar-common.css'],
  template: `
    <nav class="etabs" aria-label="Calendar Engine sections">
      @for (t of tabs(); track t.key) {
        @if (t.link) {
          <a class="etab" [routerLink]="t.link"><lucide-icon [img]="t.icon" [size]="22" />{{ t.label }}</a>
        } @else {
          <button type="button" class="etab" [class.active]="t.key === active()" [attr.aria-pressed]="t.key === active()" (click)="pick.emit(t.key)">
            <lucide-icon [img]="t.icon" [size]="22" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class CalTabs {
  readonly tabs = input.required<CalTab[]>();
  readonly active = input.required<EngineView>();
  readonly pick = output<EngineView>();
}

/** Shown until a calendar is loaded or created */
export const BLANK_CALENDAR: WorkCalendar = {
  code: '', name: '', isDefault: false, status: 'Active', scope: 'Organization', timezone: 'UTC',
  schedule: DAYS.map((day) => ({ day, working: false, start: '09:00', end: '17:00' })), breaks: [], exceptions: [], applicability: [], audit: []
};

export interface HolidayInput { name: string; date: string; type: string; applicableTo: string[]; description: string; }

const API = platformApi('calendar-engine');

/**
 * Calendars, holidays, shifts and assignments shared across the Calendar Engine pages for the session.
 * Mock mode: the sample data, changed in memory by the pages. Api mode (`api`): the Calendar Engine API; every change goes
 * through a method below, which saves it first and then shows what the server kept (a refusal is shown as a toast).
 */
@Injectable({ providedIn: 'root' })
export class CalendarStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);

  readonly api = !isMockMode();
  readonly calendars = signal<WorkCalendar[]>(CALENDARS);
  readonly holidays = signal<Holiday[]>(HOLIDAYS);
  readonly shifts = signal<Shift[]>(SHIFTS);
  readonly assignments = signal<CalAssignment[]>(ASSIGNMENTS);
  readonly settings = signal<CalSettings>(this.api ? settingsFromApi({}) : SETTINGS);

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  /** Goes up whenever calendars or holidays change on the server: working days must be read again */
  readonly version = signal(0);
  readonly scopes = this.api ? ['Organization', 'Site', 'Department', 'Team'] : SCOPES;
  readonly countries = signal<string[]>(COUNTRIES);
  readonly years = signal<number[]>(YEARS);
  /** Sites and departments a calendar can apply to (Master Data) */
  readonly targets = signal<ApiTarget[]>([]);
  readonly targetsFailed = signal(false);
  /** Days of the shown month as the server counts them, by "calendar id|date" */
  readonly days = signal<Record<string, ApiDay>>({});
  private readonly zones = signal<string[]>([]);
  readonly timezones = computed(() => this.api
    ? [...new Set([...this.calendars().map((c) => c.timezone), this.settings().timezone, browserZone(), ...this.zones()])].sort()
    : TIMEZONES);
  private started = false;
  private daysCall: Subscription | null = null;

  calendarName(code: string): string {
    return this.calendars().find((c) => c.code === code)?.name ?? code;
  }

  // ---------- loading (api mode) ----------

  /** Loads everything the engine's pages share, once; pages call it when they open */
  load(): void {
    if (!this.api || this.started || typeof window === 'undefined') return;
    this.started = true;
    this.loadCalendars();
    this.http.get<ApiShiftRow[]>(`${API}/shifts`).subscribe({ next: (r) => this.shifts.set(r.map(shiftFromApi)), error: this.fail });
    this.http.get<ApiAssignment[]>(`${API}/assignments`).subscribe({ next: (r) => this.assignments.set(r.map(assignmentFromApi)), error: this.fail });
    this.http.get<ApiSettings>(`${API}/settings`).subscribe({ next: (s) => this.settings.set(settingsFromApi(s)), error: this.fail });
    this.http.get<{ timeZones: { id: string }[] }>(`${API}/working-calendars/options`).subscribe({ next: (o) => this.zones.set(o.timeZones.map((z) => z.id)), error: this.fail });
    this.http.get<{ regions: string[]; years: number[] }>(`${API}/holidays/options`).subscribe({
      next: (o) => { this.countries.set(o.regions.length ? o.regions : COUNTRIES); this.years.set(o.years); },
      error: this.fail
    });
    this.loadTargets();
  }

  loadCalendars(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http.get<ApiCalendar[]>(`${API}/working-calendars`).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: (rows) => { this.calendars.set(rows.map(calendarFromApi)); this.changed(); },
      error: (e) => { this.error.set(platformError(e)); this.started = false; }  // reopening the page tries again
    });
  }

  private loadTargets(): void {
    type Row = Record<string, unknown> & { id?: string; isDeleted?: boolean };
    const list = (resource: string, field: string, type: string) =>
      this.http.get<Row[] | { items?: Row[] }>(`${environment.masterDataApiUrl}api/master-data/${resource}`, { params: { clientId: environment.clientId } }).pipe(
        map((r) => (Array.isArray(r) ? r : r.items ?? []).filter((x) => !x.isDeleted && x[field]).map((x): ApiTarget => ({ type, refId: x.id, name: String(x[field]) }))),
        catchError(() => { this.targetsFailed.set(true); return of<ApiTarget[]>([]); }));
    forkJoin([list('sites', 'siteName', 'Site'), list('departments', 'departmentName', 'Department')]).subscribe(([s, d]) => this.targets.set([...s, ...d]));
  }

  /** The holidays falling in a year, for every region */
  loadYear(year: number, done?: () => void): void {
    this.http.get<{ items: ApiHolidayRow[] }>(`${API}/holidays`, { params: { year } }).subscribe({
      next: (r) => {
        this.holidays.set([...this.holidays().filter((h) => !h.id.endsWith(`@${year}`)), ...r.items.map((h) => holidayFromApi(h, year))]);
        this.relink();
        done?.();
      },
      error: this.fail
    });
  }

  loadAudit(h: Holiday): void {
    this.http.get<ApiHolidayDetail>(this.holidayUrl(h)).subscribe({
      next: (d) => this.holidays.set(this.holidays().map((x) => (x.id === h.id ? { ...x, audit: holidayAudit(d) } : x))),
      error: this.fail
    });
  }

  loadDays(calendarId: string, from: string, to: string): void {
    this.daysCall?.unsubscribe();
    this.daysCall = this.http.get<{ days: ApiDay[] }>(`${API}/working-calendars/${calendarId}/days`, { params: { from, to } }).subscribe({
      next: (r) => this.days.set(Object.fromEntries(r.days.map((d) => [`${calendarId}|${d.date}`, d]))),
      error: this.fail
    });
  }

  // ---------- working calendars (api mode) ----------

  saveCalendar(c: WorkCalendar, done?: () => void): void {
    this.run(this.http.put<ApiCalendar>(`${API}/working-calendars/${c.id}`, calendarToApi(c, this.targets())), (saved) => { this.keep(saved); done?.(); });
  }

  createCalendar(f: { name: string; scope: string; timezone: string; copyFrom: string }, done: (c: WorkCalendar) => void): void {
    this.run(this.http.post<ApiCalendar>(`${API}/working-calendars`, { name: f.name, scope: f.scope, timeZone: f.timezone, copyWeekFrom: f.copyFrom || null }),
      (saved) => done(this.keep(saved)));
  }

  nextCode(done: (code: string) => void): void {
    this.http.get<{ code: string | null }>(`${API}/working-calendars/next-code`).subscribe({ next: (r) => done(r.code ?? ''), error: this.fail });
  }

  duplicateCalendar(c: WorkCalendar, done: (c: WorkCalendar) => void): void {
    this.run(this.http.post<ApiCalendar>(`${API}/working-calendars/${c.id}/duplicate`, {}), (saved) => done(this.keep(saved)));
  }

  makeDefault(c: WorkCalendar, done: () => void): void {
    this.run(this.http.post<ApiCalendar>(`${API}/working-calendars/${c.id}/default`, {}), (saved) => {
      this.keep(saved);
      this.settings.set({ ...this.settings(), defaultCalendar: saved.code });
      done();
    });
  }

  deleteCalendar(c: WorkCalendar, done: () => void): void {
    this.run(this.http.delete(`${API}/working-calendars/${c.id}`), () => {
      this.calendars.set(this.calendars().filter((x) => x.id !== c.id));
      this.shifts.set(this.shifts().filter((s) => s.calendar !== c.code));
      this.assignments.set(this.assignments().filter((a) => a.calendar !== c.code));
      this.changed();
      done();
    });
  }

  // ---------- holidays (api mode) ----------

  /** Creates a holiday (`cur` null; `like`: the one it is copied from) or updates `cur`; `done` gets its id in the list */
  saveHoliday(cur: Holiday | null, f: HolidayInput, country: string, done: (id: string) => void, like: Holiday | null = cur): void {
    const body = {
      name: f.name.trim(), type: f.type, description: f.description.trim(), applicableTo: applicableToApi(f.applicableTo, like?.targets ?? [], like?.country ?? country),
      // A yearly holiday shows this year's date: leave its first date alone unless it was changed
      date: cur && cur.date === f.date ? undefined : f.date
    };
    const call = cur
      ? this.http.put<ApiHolidayDetail>(this.holidayUrl(cur), body)
      : this.http.post<ApiHolidayDetail>(`${API}/holidays`, { ...body, region: country }).pipe(concatMap((d) => this.linkFirst(d)));
    this.run(call, ({ holiday: h }) => {
      const year = +f.date.slice(0, 4);
      if (cur && !cur.date.startsWith(String(year))) this.loadYear(+cur.date.slice(0, 4));
      this.loadYear(year, () => { this.changed(); done(`${h.holidayCalendarId}:${h.key}@${year}`); });
    });
  }

  /** A holiday whose holiday calendar no working calendar takes yet is applied to the default one */
  private linkFirst(d: ApiHolidayDetail): Observable<ApiHolidayDetail> {
    const { holidayCalendarId: listId, holidayCalendarCode: listCode, key } = d.holiday;
    const target = this.calendars().find((c) => c.isDefault);
    if (!target || this.calendars().some((c) => c.holidayCodes?.includes(listCode))) return of(d);
    return this.http.put<ApiCalendar>(`${API}/holidays/${listId}/${key}/calendars/${target.id}`, { linked: true }).pipe(
      map((saved) => { this.keep(saved); return d; }),
      catchError((e) => { this.fail(e); return of(d); }));
  }

  setHolidayStatus(hs: Holiday[], status: HolidayStatus, done: () => void): void {
    this.eachHoliday(hs, (h) => this.http.put(this.holidayUrl(h), { status }), done);
  }

  deleteHolidays(hs: Holiday[], done: () => void): void {
    this.eachHoliday(hs, (h) => this.http.delete(this.holidayUrl(h)), done);
  }

  linkHoliday(h: Holiday, code: string, linked: boolean, done: () => void): void {
    const cal = this.calendars().find((c) => c.code === code);
    if (!cal) return;
    this.run(this.http.put<ApiCalendar>(`${this.holidayUrl(h)}/calendars/${cal.id}`, { linked }), (saved) => { this.keep(saved); this.loadAudit(h); done(); });
  }

  /** One after another: the holidays of a region are saved in one record. Whatever was done before a failure is shown. */
  private eachHoliday(hs: Holiday[], call: (h: Holiday) => Observable<unknown>, done: () => void): void {
    const years = [...new Set(hs.map((h) => +h.date.slice(0, 4)))];
    const reload = (then?: () => void) => years.forEach((y, i) => this.loadYear(y, i === years.length - 1 ? () => { this.changed(); then?.(); } : undefined));
    this.run(from(hs).pipe(concatMap(call), last(null, null)), () => reload(done), () => reload());
  }

  // ---------- shifts, assignments and settings (api mode) ----------

  addShift(s: Omit<Shift, 'code'>, done: () => void): void {
    this.run(this.http.post<ApiShiftRow>(`${API}/shifts`, shiftToApi(s)), (row) => { this.shifts.set([...this.shifts(), shiftFromApi(row)]); done(); });
  }

  removeShift(s: Shift, done: () => void): void {
    this.run(this.http.delete(`${API}/shifts/${s.id}`), () => { this.shifts.set(this.shifts().filter((x) => x.id !== s.id)); done(); });
  }

  assign(a: { calendar: string; assignedTo: string; type: string; from: string }, done: () => void): void {
    this.run(this.http.post<ApiAssignment>(`${API}/assignments`, { calendarCode: a.calendar, assignedTo: a.assignedTo.trim(), type: a.type, from: a.from }), (row) => {
      this.assignments.set([...this.assignments(), assignmentFromApi(row)]);
      done();
    });
  }

  unassign(a: CalAssignment, done: () => void): void {
    this.run(this.http.delete(`${API}/assignments/${a.id}`), () => { this.assignments.set(this.assignments().filter((x) => x.id !== a.id)); done(); });
  }

  saveSettings(s: CalSettings, done: () => void): void {
    this.run(this.http.put<ApiSettings>(`${API}/settings`, settingsToApi(s)), (saved) => {
      this.settings.set(settingsFromApi(saved));
      if (this.calendars().find((c) => c.isDefault)?.code !== saved.defaultCalendar) this.loadCalendars();
      done();
    });
  }

  // ---------- helpers ----------

  private readonly fail = (e: unknown): void => this.toast.show(platformError(e));

  private holidayUrl(h: Holiday): string { return `${API}/holidays/${h.listId}/${encodeURIComponent(h.key ?? '')}`; }

  /** One change at a time: a calendar is saved whole, so an overlapping save would undo the one before it */
  private run<T>(call: Observable<T>, ok: (value: T) => void, failed?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    call.pipe(finalize(() => this.saving.set(false))).subscribe({ next: ok, error: (e) => { this.fail(e); failed?.(); } });
  }

  /** Shows a calendar as the server saved it */
  private keep(saved: ApiCalendar): WorkCalendar {
    const cal = calendarFromApi(saved);
    const rows = this.calendars().map((c) => (c.id === cal.id ? cal : cal.isDefault ? { ...c, isDefault: false } : c));
    this.calendars.set(rows.some((c) => c.id === cal.id) ? rows : [...rows, cal]);
    this.changed();
    return cal;
  }

  private changed(): void {
    this.relink();
    this.version.update((v) => v + 1);
  }

  /** Which working calendars take each holiday: those with its holiday calendar that don't leave it out */
  private relink(): void {
    this.holidays.set(this.holidays().map((h) => ({
      ...h,
      calendars: this.calendars().filter((c) => c.holidayCodes?.includes(h.listCode ?? '') && !c.excludedHolidays?.includes(`${h.listId}:${h.key}`)).map((c) => c.code)
    })));
  }
}

// ---------- date helpers (dates are local "YYYY-MM-DD" strings) ----------

const pad = (n: number) => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const WD = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

export function ymd(year: number, month0: number, day: number): string {
  const d = new Date(year, month0, day);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

export function parseYmd(s: string): Date {
  const [y, m, d] = s.split('-').map(Number);
  return new Date(y ?? 2026, (m ?? 1) - 1, d ?? 1);
}

/** Monday = 0 … Sunday = 6 */
export function weekdayIdx(s: string): number {
  return (parseYmd(s).getDay() + 6) % 7;
}

/** "Thu, 19 Mar 2026" */
export function dayLabel(s: string): string {
  const d = parseYmd(s);
  return `${WD[d.getDay()]}, ${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}`;
}

/** Minutes between two "HH:mm" times; an end at or before the start runs past midnight (00:00 – 00:00 = 24h) */
export function shiftMinutes(start: string, end: string): number {
  const toMin = (t: string) => { const [h, m] = t.split(':').map(Number); return (h ?? 0) * 60 + (m ?? 0); };
  const diff = toMin(end) - toMin(start);
  return diff > 0 ? diff : diff + 1440;
}

type Hours = { working: boolean; start: string; end: string; shifts?: { start: string; end: string }[] };

/** Working minutes of a scheduled day over all its shifts */
export function hoursMinutes(d: Hours): number {
  return spansOf(d).reduce((sum, s) => sum + shiftMinutes(s.start, s.end), 0);
}

/** "08:00 – 12:00, 13:00 – 17:00" */
export function hoursLabel(d: Hours): string {
  return spansOf(d).map((s) => timeRange(s.start, s.end)).join(', ');
}

/** 540 → "9h", 270 → "4h 30m" */
export function fmtHours(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = Math.round(minutes % 60);
  return m ? `${h}h ${pad(m)}m` : `${h}h`;
}

/** "00:00" end shown as "24:00" for full-day schedules */
export function timeRange(start: string, end: string): string {
  return `${start} – ${end === '00:00' ? '24:00' : end}`;
}

export interface GridCell { key: string; day: number; inMonth: boolean; }

/** Monday-first month grid with leading / trailing days of the neighbouring months */
export function monthGrid(year: number, month0: number): GridCell[] {
  const first = new Date(year, month0, 1);
  const offset = (first.getDay() + 6) % 7;
  const days = new Date(year, month0 + 1, 0).getDate();
  const rows = Math.ceil((offset + days) / 7);
  return Array.from({ length: rows * 7 }, (_, i) => {
    const d = new Date(year, month0, 1 - offset + i);
    return { key: ymd(d.getFullYear(), d.getMonth(), d.getDate()), day: d.getDate(), inMonth: d.getMonth() === month0 };
  });
}

export type DayKind = 'working' | 'off' | 'holiday' | 'exception';

/** How a working calendar treats one date */
export function dayInfo(cal: WorkCalendar, date: string, holidays: Holiday[]): { kind: DayKind; minutes: number; note: string } {
  const holiday = holidays.find((h) => h.date === date && h.status === 'Active' && h.calendars.includes(cal.code));
  if (holiday) return { kind: 'holiday', minutes: 0, note: holiday.name };
  const ex = cal.exceptions.find((e) => e.date === date);
  if (ex) return { kind: 'exception', minutes: ex.working ? shiftMinutes(ex.start, ex.end) : 0, note: ex.working ? `${ex.name} · ${timeRange(ex.start, ex.end)}` : `${ex.name} · Non-working` };
  const s = cal.schedule[weekdayIdx(date)]!;
  return s.working
    ? { kind: 'working', minutes: shiftMinutes(s.start, s.end), note: `Working day · ${timeRange(s.start, s.end)}` }
    : { kind: 'off', minutes: 0, note: 'Non-working day (weekend)' };
}

/** The same for a day the server worked out (yearly and multi-day holidays, optional ones, unpaid breaks) */
export function serverDayInfo(d: ApiDay): { kind: DayKind; minutes: number; note: string } {
  const hours = d.shifts.map((s) => `${s.start} – ${s.end}`).join(', ');
  if (d.source === 'Holiday') return { kind: 'holiday', minutes: 0, note: d.reason ?? 'Holiday' };
  if (d.source === 'Exception') return { kind: 'exception', minutes: d.workingMinutes, note: `${d.reason ?? 'Exception'} · ${hours || 'Non-working'}` };
  return d.workingMinutes > 0 ? { kind: 'working', minutes: d.workingMinutes, note: `Working day · ${hours}` } : { kind: 'off', minutes: 0, note: 'Non-working day' };
}

export function today(): string {
  const d = new Date();
  return ymd(d.getFullYear(), d.getMonth(), d.getDate());
}

export function nowStamp(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** "2026-11-27 10:24" → "27 Nov 2026 10:24" */
export function stampLabel(s: string): string {
  const [date, time] = s.split(' ');
  const d = parseYmd(date ?? '');
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}${time ? ' ' + time : ''}`;
}
