import { HttpClient } from '@angular/common/http';
import { Component, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CalendarDays, LucideAngularModule, Pencil, Plus, Trash2, X } from 'lucide-angular';
import { Observable } from 'rxjs';
import { Toast } from '../../../kit';
import { platformApi, platformError } from '../../../shared/platform-api';

/** A holiday as a holiday list keeps it (sent back unchanged when the list itself is saved) */
interface ApiListHoliday { key: string; name: string; date: string; type: string; status: string; [field: string]: unknown }

/** GET /holiday-calendars: a list of holidays working calendars take as days off */
interface ApiHolidayList { id: string; code: string; name: string; description: string | null; region: string | null; status: string; holidays: ApiListHoliday[] }

interface ApiOccurrence { date: string; dayOfWeek: string; key: string; name: string; type: string; closesDay: boolean }

interface ListForm { id: string | null; code: string; name: string; region: string; description: string; status: string }

const API = platformApi('calendar-engine');
const BLANK: ListForm = { id: null, code: '', name: '', region: '', description: '', status: 'Active' };

/**
 * Holiday lists (api mode): the holiday calendars working calendars take whole. Add, rename, set inactive or delete a
 * list, see which working calendars use it and the days it closes in a year.
 */
@Component({
  selector: 'cal-holiday-lists',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../calendar-common.css'],
  styles: [`
    .hl-head { display: flex; align-items: center; gap: 10px; margin-bottom: 12px; }
    .hl-form { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 10px; margin-bottom: 12px; padding: 12px; border: 1px solid var(--mp-border); border-radius: 10px; }
    .hl-form label { display: grid; gap: 4px; font-size: 12.5px; }
    .hl-form .hl-acts { display: flex; align-items: end; gap: 8px; }
    .hl-days { margin-top: 12px; }
  `],
  template: `
    <section class="card">
      <div class="hl-head">
        <h3 class="panel-title sm grow"><lucide-icon [img]="I.CalendarDays" [size]="20" />Holiday Lists ({{ lists().length }})</h3>
        <select class="select-sm" [ngModel]="status()" (ngModelChange)="status.set($event); load()" aria-label="List status">
          <option value="">All statuses</option>
          @for (s of statuses(); track s) { <option [value]="s">{{ s }}</option> }
        </select>
        <button type="button" class="btn btn-outline btn-sm" (click)="edit(null)"><lucide-icon [img]="I.Plus" [size]="15" />New List</button>
      </div>

      @if (form(); as f) {
        <div class="hl-form">
          <label>Code <input class="control" type="text" maxlength="30" [ngModel]="f.code" (ngModelChange)="patch({ code: $event })" placeholder="Numbered when empty" /></label>
          <label>Name * <input class="control" type="text" maxlength="150" [ngModel]="f.name" (ngModelChange)="patch({ name: $event })" /></label>
          <label>Country / Region <input class="control" type="text" maxlength="100" [ngModel]="f.region" (ngModelChange)="patch({ region: $event })" /></label>
          <label>Status
            <select class="control" [ngModel]="f.status" (ngModelChange)="patch({ status: $event })">
              @for (s of statuses(); track s) { <option [value]="s">{{ s }}</option> }
            </select>
          </label>
          <label>Description <input class="control" type="text" maxlength="2000" [ngModel]="f.description" (ngModelChange)="patch({ description: $event })" /></label>
          <div class="hl-acts">
            <button type="button" class="btn btn-primary btn-sm" [disabled]="saving()" (click)="save()">Save</button>
            <button type="button" class="btn btn-outline btn-sm" (click)="form.set(null)">Cancel</button>
          </div>
        </div>
      }

      <table class="tbl tbl-compact">
        <thead><tr><th>Code</th><th>Name</th><th>Region</th><th>Holidays</th><th>Status</th><th class="center">Actions</th></tr></thead>
        <tbody>
          @for (l of lists(); track l.id) {
            <tr class="clickable" [class.selected]="openId() === l.id" (click)="open(l)">
              <td>{{ l.code }}</td><td>{{ l.name }}</td><td>{{ l.region || '–' }}</td><td>{{ l.holidays.length }}</td>
              <td><span class="pill" [class.pill--green]="l.status === 'Active'">{{ l.status }}</span></td>
              <td class="center" (click)="$event.stopPropagation()">
                <button type="button" class="icon-btn" (click)="edit(l)" [attr.aria-label]="'Edit ' + l.name"><lucide-icon [img]="I.Pencil" [size]="16" /></button>
                <button type="button" class="icon-btn" (click)="remove(l)" [attr.aria-label]="'Delete ' + l.name"><lucide-icon [img]="I.Trash2" [size]="16" /></button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="empty">{{ loading() ? 'Loading…' : error() || 'No holiday lists yet' }}</td></tr>
          }
        </tbody>
      </table>

      @if (openId()) {
        <div class="hl-days">
          <div class="hl-head">
            <strong class="grow">{{ openName() }} – {{ year() }}</strong>
            <span class="muted">Used by: {{ usedBy().length ? usedBy().join(', ') : 'no working calendar' }}</span>
            <button type="button" class="icon-btn" (click)="openId.set('')" aria-label="Close"><lucide-icon [img]="I.X" [size]="16" /></button>
          </div>
          <table class="tbl tbl-compact">
            <thead><tr><th>Date</th><th>Day</th><th>Holiday</th><th>Type</th><th>Closes the day</th></tr></thead>
            <tbody>
              @for (d of days(); track d.date + d.key) {
                <tr><td>{{ d.date }}</td><td>{{ d.dayOfWeek }}</td><td>{{ d.name }}</td><td>{{ d.type }}</td><td>{{ d.closesDay ? 'Yes' : 'No' }}</td></tr>
              } @empty { <tr><td colspan="5" class="empty">No holidays fall in {{ year() }}</td></tr> }
            </tbody>
          </table>
        </div>
      }
    </section>
  `
})
export class HolidayLists {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  /** A list was added, changed or removed: the holidays shown should be read again */
  readonly changed = output<void>();

  protected readonly I = { CalendarDays, Plus, Pencil, Trash2, X };
  protected readonly lists = signal<ApiHolidayList[]>([]);
  protected readonly statuses = signal<string[]>(['Active', 'Inactive']);
  protected readonly status = signal('');
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly saving = signal(false);
  protected readonly form = signal<ListForm | null>(null);
  protected readonly openId = signal('');
  protected readonly openName = signal('');
  protected readonly usedBy = signal<string[]>([]);
  protected readonly days = signal<ApiOccurrence[]>([]);
  protected readonly year = signal(new Date().getFullYear());

  constructor() {
    if (typeof window === 'undefined') return;
    this.http.get<{ statuses: string[] }>(`${API}/holiday-calendars/options`).subscribe({ next: (o) => this.statuses.set(o.statuses), error: () => undefined });
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set('');
    const params: Record<string, string> = this.status() ? { status: this.status() } : {};
    this.http.get<ApiHolidayList[]>(`${API}/holiday-calendars`, { params }).subscribe({
      next: (rows) => { this.loading.set(false); this.lists.set(rows); },
      error: (e) => { this.loading.set(false); this.error.set(platformError(e)); }
    });
  }

  protected open(l: ApiHolidayList): void {
    this.openId.set(l.id);
    this.openName.set(l.name);
    this.usedBy.set([]);
    this.days.set([]);
    this.http.get<{ usedByCalendars: string[] }>(`${API}/holiday-calendars/${l.id}`).subscribe({
      next: (d) => this.usedBy.set(d.usedByCalendars), error: (e) => this.toast.show(platformError(e))
    });
    this.http.get<{ holidays: ApiOccurrence[] }>(`${API}/holiday-calendars/${l.id}/holidays`, { params: { year: this.year() } }).subscribe({
      next: (r) => this.days.set(r.holidays), error: (e) => this.toast.show(platformError(e))
    });
  }

  protected edit(l: ApiHolidayList | null): void {
    this.form.set(l ? { id: l.id, code: l.code, name: l.name, region: l.region ?? '', description: l.description ?? '', status: l.status } : { ...BLANK });
  }

  protected patch(p: Partial<ListForm>): void {
    this.form.update((f) => (f ? { ...f, ...p } : f));
  }

  protected save(): void {
    const f = this.form();
    if (!f) return;
    if (!f.name.trim()) { this.toast.show('Give the list a name'); return; }
    // A list is saved whole: its holidays go back as they are
    const holidays = f.id ? this.lists().find((l) => l.id === f.id)?.holidays ?? [] : [];
    const body = { code: f.code.trim() || null, name: f.name.trim(), region: f.region.trim() || null, description: f.description.trim() || null, status: f.status, holidays };
    this.run(f.id ? this.http.put(`${API}/holiday-calendars/${f.id}`, body) : this.http.post(`${API}/holiday-calendars`, body), () => {
      this.form.set(null);
      this.toast.show(f.id ? `${f.name.trim()} saved` : `${f.name.trim()} added`);
    });
  }

  protected remove(l: ApiHolidayList): void {
    if (typeof confirm === 'function' && !confirm(`Delete the holiday list ${l.code} ${l.name}?`)) return;
    this.run(this.http.delete(`${API}/holiday-calendars/${l.id}`), () => {
      if (this.openId() === l.id) this.openId.set('');
      this.toast.show(`${l.name} deleted`);
    });
  }

  private run(call: Observable<unknown>, ok: () => void): void {
    if (this.saving()) return;
    this.saving.set(true);
    call.subscribe({
      next: () => { this.saving.set(false); ok(); this.load(); this.changed.emit(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); }
    });
  }
}
