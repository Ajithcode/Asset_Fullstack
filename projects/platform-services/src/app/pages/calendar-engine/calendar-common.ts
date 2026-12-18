import { Component, Injectable, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CalendarCheck, CalendarCog, CalendarDays, Calendar, LucideAngularModule, LucideIconData, Timer, TriangleAlert } from 'lucide-angular';
import {
  ASSIGNMENTS, CALENDARS, CalAssignment, CalSettings, HOLIDAYS, Holiday, SETTINGS, SHIFTS, Shift, WorkCalendar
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

/** Calendars, holidays, shifts and assignments shared across the Calendar Engine pages for the session */
@Injectable({ providedIn: 'root' })
export class CalendarStore {
  readonly calendars = signal<WorkCalendar[]>(CALENDARS);
  readonly holidays = signal<Holiday[]>(HOLIDAYS);
  readonly shifts = signal<Shift[]>(SHIFTS);
  readonly assignments = signal<CalAssignment[]>(ASSIGNMENTS);
  readonly settings = signal<CalSettings>(SETTINGS);

  calendarName(code: string): string {
    return this.calendars().find((c) => c.code === code)?.name ?? code;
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
