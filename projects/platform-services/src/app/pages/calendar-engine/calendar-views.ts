import { sampleDay } from 'shared-ui';
import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Plus, Search, Trash2 } from 'lucide-angular';
import { Toast, downloadCsv } from '../../kit';
import {
  CalAssignment, CalSettings, CalendarStore, DAYS, EngineView, MONTH_NAMES, SCOPES, TIMEZONES, dayLabel, fmtHours, shiftMinutes, timeRange
} from './calendar-common';

interface ExceptionForm { calendar: string; date: string; name: string; working: boolean; start: string; end: string; }
interface AssignmentForm { calendar: string; assignedTo: string; type: string; from: string; }

/** In-page content of the engine tabs that have no menu page: Shift Calendar, Exception Days, Calendar Assignments, Calendar Settings */
@Component({
  selector: 'cal-engine-views',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './calendar-views.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './calendar-common.css'],
  styles: [`
    .area-row { display: grid; grid-template-columns: repeat(6, minmax(0, 1fr)) auto; gap: 10px; align-items: end; margin-bottom: 14px; }
    .settings { max-width: 760px; }
    @media (max-width: 1100px) { .area-row { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  `]
})
export class CalEngineViews {
  readonly view = input.required<EngineView>();
  protected readonly store = inject(CalendarStore);
  private readonly toast = inject(Toast);
  protected readonly I = { Plus, Search, Trash2 };
  protected readonly dayLabel = dayLabel;
  protected readonly fmtHours = fmtHours;
  protected readonly shiftMinutes = shiftMinutes;
  protected readonly timeRange = timeRange;
  protected readonly scopes = SCOPES;
  protected readonly timezones = TIMEZONES;
  protected readonly days = DAYS;
  protected readonly months = MONTH_NAMES;

  // ---- shifts ----
  readonly shiftSearch = signal('');
  readonly shifts = computed(() => {
    const q = this.shiftSearch().trim().toLowerCase();
    return this.store.shifts().filter((s) => !q || `${s.code} ${s.name} ${this.store.calendarName(s.calendar)}`.toLowerCase().includes(q));
  });

  exportShifts(): void {
    downloadCsv('shift-calendar', ['Code', 'Shift', 'Calendar', 'Hours', 'Days', 'Headcount'],
      this.shifts().map((s) => [s.code, s.name, this.store.calendarName(s.calendar), timeRange(s.start, s.end), s.days, s.headcount]));
  }

  // ---- exceptions ----
  readonly exceptions = computed(() => this.store.calendars()
    .flatMap((c) => c.exceptions.map((e) => ({ ...e, calendar: c.code, calendarName: c.name })))
    .sort((a, b) => a.date.localeCompare(b.date)));
  readonly exForm = signal<ExceptionForm>({ calendar: 'CAL-001', date: '', name: '', working: false, start: '08:00', end: '17:00' });
  readonly exTried = signal(false);

  patchEx(p: Partial<ExceptionForm>): void { this.exForm.set({ ...this.exForm(), ...p }); }

  addException(): void {
    this.exTried.set(true);
    const f = this.exForm();
    if (!f.date || !f.name.trim()) return;
    const cal = this.store.calendars().find((c) => c.code === f.calendar);
    if (cal?.exceptions.some((e) => e.date === f.date)) { this.toast.show(`${cal.name} already has an exception on ${dayLabel(f.date)}`); return; }
    this.store.calendars.set(this.store.calendars().map((c) => c.code === f.calendar
      ? { ...c, exceptions: [...c.exceptions, { date: f.date, name: f.name.trim(), working: f.working, start: f.start, end: f.end }] }
      : c));
    this.toast.show(`Exception day added to ${cal?.name ?? f.calendar}`);
    this.exForm.set({ ...f, date: '', name: '' });
    this.exTried.set(false);
  }

  removeException(calendar: string, date: string): void {
    this.store.calendars.set(this.store.calendars().map((c) => c.code === calendar ? { ...c, exceptions: c.exceptions.filter((e) => e.date !== date) } : c));
    this.toast.show('Exception day removed');
  }

  // ---- assignments ----
  readonly asForm = signal<AssignmentForm>({ calendar: '', assignedTo: '', type: 'Site', from: sampleDay(35) });
  readonly asTried = signal(false);

  patchAs(p: Partial<AssignmentForm>): void { this.asForm.set({ ...this.asForm(), ...p }); }

  addAssignment(): void {
    this.asTried.set(true);
    const f = this.asForm();
    if (!f.calendar || !f.assignedTo.trim() || !f.from) return;
    const row: CalAssignment = { calendar: f.calendar, assignedTo: f.assignedTo.trim(), type: f.type, from: f.from, status: 'Assigned' };
    this.store.assignments.set([...this.store.assignments(), row]);
    this.toast.show(`${this.store.calendarName(f.calendar)} assigned to ${row.assignedTo}`);
    this.asForm.set({ calendar: '', assignedTo: '', type: 'Site', from: sampleDay(35) });
    this.asTried.set(false);
  }

  removeAssignment(i: number): void {
    this.store.assignments.set(this.store.assignments().filter((_, idx) => idx !== i));
    this.toast.show('Assignment removed');
  }

  // ---- settings ----
  readonly settings = signal<CalSettings>({ ...this.store.settings() });

  patchSettings(p: Partial<CalSettings>): void { this.settings.set({ ...this.settings(), ...p }); }

  saveSettings(): void {
    this.store.settings.set({ ...this.settings() });
    this.toast.show('Calendar settings saved');
  }

  resetSettings(): void { this.settings.set({ ...this.store.settings() }); }
}
