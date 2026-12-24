import { sampleDay } from 'shared-ui';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Plus, Search, Trash2 } from 'lucide-angular';
import { Toast, downloadCsv } from '../../kit';
import {
  CalAssignment, CalSettings, CalendarStore, DAYS, EngineView, Shift, MONTH_NAMES, dayLabel, fmtHours, hoursLabel, shiftMinutes, timeRange, today
} from './calendar-common';

interface ExceptionForm { calendar: string; date: string; name: string; working: boolean; start: string; end: string; }
interface AssignmentForm { calendar: string; assignedTo: string; type: string; from: string; }

const BLANK_SHIFT: Omit<Shift, 'code'> = { name: '', calendar: '', start: '08:00', end: '17:00', days: 'Mon – Fri', headcount: 0 };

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
  protected readonly hoursLabel = hoursLabel;
  protected readonly scopes = this.store.scopes;
  protected readonly timezones = this.store.timezones;
  protected readonly days = DAYS;
  protected readonly months = MONTH_NAMES;

  constructor() {
    if (!this.store.api) return;
    // The forms start from what the server has, also when it arrives after this tab was opened
    effect(() => { const s = this.store.settings(); untracked(() => this.settings.set({ ...s })); });
    effect(() => {
      const list = this.store.calendars();
      untracked(() => {
        if (!list.some((c) => c.code === this.exForm().calendar)) this.patchEx({ calendar: (list.find((c) => c.isDefault) ?? list[0])?.code ?? '' });
      });
    });
  }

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

  readonly shiftDays = ['All days', 'Mon – Fri', 'Mon – Thu', 'Mon – Sat', 'Sat – Sun', ...DAYS.map((d) => d.slice(0, 3))];
  readonly shForm = signal<Omit<Shift, 'code'>>({ ...BLANK_SHIFT });
  readonly shTried = signal(false);

  patchShift(p: Partial<Omit<Shift, 'code'>>): void { this.shForm.set({ ...this.shForm(), ...p }); }

  addShift(): void {
    this.shTried.set(true);
    const f = this.shForm();
    if (!f.name.trim() || !f.calendar || !f.start || !f.end || !(f.headcount >= 0)) return;
    const done = () => {
      this.toast.show(`Shift ${f.name.trim()} added to ${this.store.calendarName(f.calendar)}`);
      this.shForm.set({ ...BLANK_SHIFT });
      this.shTried.set(false);
    };
    if (this.store.api) { this.store.addShift(f, done); return; }
    const last = this.store.shifts().reduce((m, s) => Math.max(m, Number(s.code.slice(3)) || 0), 0);
    this.store.shifts.set([...this.store.shifts(), { ...f, name: f.name.trim(), code: `SH-${String(last + 1).padStart(2, '0')}` }]);
    done();
  }

  removeShift(s: Shift): void {
    const done = () => this.toast.show(`Shift ${s.name} removed`);
    if (this.store.api) { this.store.removeShift(s, done); return; }
    this.store.shifts.set(this.store.shifts().filter((x) => x !== s));
    done();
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
    const done = () => {
      this.toast.show(`Exception day added to ${cal?.name ?? f.calendar}`);
      this.exForm.set({ ...f, date: '', name: '' });
      this.exTried.set(false);
    };
    if (this.store.api) {
      if (!cal) { this.toast.show('Create a working calendar first'); return; }
      this.store.saveCalendar({ ...cal, exceptions: [...cal.exceptions, { date: f.date, name: f.name.trim(), working: f.working, start: f.start, end: f.end }] }, done);
      return;
    }
    this.store.calendars.set(this.store.calendars().map((c) => c.code === f.calendar
      ? { ...c, exceptions: [...c.exceptions, { date: f.date, name: f.name.trim(), working: f.working, start: f.start, end: f.end }] }
      : c));
    done();
  }

  removeException(calendar: string, date: string): void {
    if (this.store.api) {
      const cal = this.store.calendars().find((c) => c.code === calendar);
      if (cal) this.store.saveCalendar({ ...cal, exceptions: cal.exceptions.filter((e) => e.date !== date) }, () => this.toast.show('Exception day removed'));
      return;
    }
    this.store.calendars.set(this.store.calendars().map((c) => c.code === calendar ? { ...c, exceptions: c.exceptions.filter((e) => e.date !== date) } : c));
    this.toast.show('Exception day removed');
  }

  // ---- assignments ----
  readonly asForm = signal<AssignmentForm>(this.blankAssignment());
  readonly asTried = signal(false);

  private blankAssignment(): AssignmentForm { return { calendar: '', assignedTo: '', type: 'Site', from: this.store.api ? today() : sampleDay(35) }; }

  patchAs(p: Partial<AssignmentForm>): void { this.asForm.set({ ...this.asForm(), ...p }); }

  addAssignment(): void {
    this.asTried.set(true);
    const f = this.asForm();
    if (!f.calendar || !f.assignedTo.trim() || !f.from) return;
    const done = () => {
      this.toast.show(`${this.store.calendarName(f.calendar)} assigned to ${f.assignedTo.trim()}`);
      this.asForm.set(this.blankAssignment());
      this.asTried.set(false);
    };
    if (this.store.api) { this.store.assign(f, done); return; }
    const row: CalAssignment = { calendar: f.calendar, assignedTo: f.assignedTo.trim(), type: f.type, from: f.from, status: 'Assigned' };
    this.store.assignments.set([...this.store.assignments(), row]);
    done();
  }

  removeAssignment(i: number): void {
    if (this.store.api) { this.store.unassign(this.store.assignments()[i]!, () => this.toast.show('Assignment removed')); return; }
    this.store.assignments.set(this.store.assignments().filter((_, idx) => idx !== i));
    this.toast.show('Assignment removed');
  }

  // ---- settings ----
  readonly settings = signal<CalSettings>({ ...this.store.settings() });

  patchSettings(p: Partial<CalSettings>): void { this.settings.set({ ...this.settings(), ...p }); }

  saveSettings(): void {
    if (this.store.api) { this.store.saveSettings(this.settings(), () => this.toast.show('Calendar settings saved')); return; }
    this.store.settings.set({ ...this.settings() });
    this.toast.show('Calendar settings saved');
  }

  resetSettings(): void { this.settings.set({ ...this.store.settings() }); }
}
