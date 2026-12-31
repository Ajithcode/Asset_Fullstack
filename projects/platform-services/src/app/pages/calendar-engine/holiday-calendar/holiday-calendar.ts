import { sampleDay } from 'shared-ui';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalendarCheck, CalendarDays, CalendarX, ChevronLeft, ChevronRight, CircleCheck, Copy, EllipsisVertical, Funnel, LucideAngularModule,
  Pencil, Plus, Search, Star, Trash2, Users
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, nextId } from '../../../kit';
import {
  CRUMB_ENGINE, CRUMB_ROOT, CalTabs, CalendarStore, DAY_SHORT, EngineView, HOLIDAY_TYPES, Holiday, HolidayStatus, HolidayType,
  MONTH_NAMES, calendarTabs, dayLabel, monthGrid, nowStamp, parseYmd, stampLabel, today
} from '../calendar-common';
import { CalEngineViews } from '../calendar-views';
import { HolidayLists } from './holiday-lists';
import { APPLICABLE_SCOPES, BOTTOM_TABS, BottomTab, PAGE_SUBTITLE, PAGE_TITLE, START_HOLIDAY, TYPE_PILL } from './holiday-calendar.data';

type Mode = 'view' | 'edit' | 'new';
interface HolidayForm { name: string; date: string; type: HolidayType | ''; applicableTo: string[]; description: string; }

@Component({
  selector: 'sps-calendar-holiday-calendar',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CalTabs, CalEngineViews, HolidayLists],
  templateUrl: './holiday-calendar.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../calendar-common.css', './holiday-calendar.css']
})
export class HolidayCalendarPage {
  private readonly store = inject(CalendarStore);
  private readonly toast = inject(Toast);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Holiday Calendar' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = calendarTabs('holiday');
  protected readonly years = this.store.years;
  protected readonly countries = this.store.countries;
  protected readonly types = HOLIDAY_TYPES;
  protected readonly bottomTabs = BOTTOM_TABS;
  protected readonly weekdays = DAY_SHORT;
  protected readonly typePill = TYPE_PILL;
  protected readonly I = { CalendarDays, Plus, Search, Funnel, EllipsisVertical, CircleCheck, Pencil, Copy, Trash2, ChevronLeft, ChevronRight };
  protected readonly dayLabel = dayLabel;
  protected readonly stampLabel = stampLabel;

  readonly view = signal<EngineView>('holiday');
  protected readonly api = this.store.api;

  /** A holiday list changed: the holidays of the year shown are read again */
  protected listsChanged(): void {
    this.store.loadYear(this.year());
  }
  readonly holidays = this.store.holidays;
  readonly calendars = this.store.calendars;
  readonly year = signal(this.store.api ? new Date().getFullYear() : 2026);
  readonly country = signal('India');
  readonly countryAll = computed(() => `All (${this.country()})`);
  readonly applicableOptions = computed(() => [...new Set([this.countryAll(), ...APPLICABLE_SCOPES, ...this.form().applicableTo])]);

  // ---- list ----
  readonly search = signal('');
  readonly typeFilter = signal('');
  readonly statusFilter = signal<'' | HolidayStatus>('');
  readonly filterOpen = signal(false);
  readonly page = signal(1);
  readonly pageSize = signal(10);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);
  readonly confirmDelete = signal(false);

  /** Holidays of the chosen year and country (KPIs, mini calendar) */
  readonly yearHolidays = computed(() => this.holidays()
    .filter((h) => this.inCountry(h) && h.date.startsWith(String(this.year())))
    .sort((a, b) => a.date.localeCompare(b.date)));
  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.yearHolidays().filter((h) =>
      (!q || `${h.name} ${h.type} ${dayLabel(h.date)} ${h.applicableTo.join(' ')}`.toLowerCase().includes(q)) &&
      (!this.typeFilter() || h.type === this.typeFilter()) &&
      (!this.statusFilter() || h.status === this.statusFilter()));
  });
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly paged = computed(() => {
    const start = (Math.min(this.page(), this.totalPages()) - 1) * this.pageSize();
    return this.filtered().slice(start, start + this.pageSize());
  });
  readonly pageNumbers = computed(() => Array.from({ length: this.totalPages() }, (_, i) => i + 1));
  readonly rangeLabel = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    const start = (Math.min(this.page(), this.totalPages()) - 1) * this.pageSize();
    return `Showing ${start + 1} – ${Math.min(start + this.pageSize(), n)} of ${n}`;
  });
  readonly allPageChecked = computed(() => this.paged().length > 0 && this.paged().every((h) => this.checked().has(h.id)));

  readonly kpis = computed<Kpi[]>(() => {
    const all = this.yearHolidays();
    const active = all.filter((h) => h.status === 'Active');
    const byType = (t: HolidayType) => String(active.filter((h) => h.type === t).length);
    return [
      { label: 'Total Holidays', value: String(active.length), icon: CalendarDays, tone: 'white' },
      { label: 'Public Holidays', value: byType('Public'), icon: CalendarCheck, tone: 'green' },
      { label: 'Organization Holidays', value: byType('Organization'), icon: Users, tone: 'purple' },
      { label: 'Optional Holidays', value: byType('Optional'), icon: Star, tone: 'amber' },
      { label: 'Cancelled / Excluded', value: String(all.length - active.length), icon: CalendarX, tone: 'red' }
    ];
  });

  // ---- details ----
  readonly selectedId = signal(this.store.api ? '' : START_HOLIDAY);
  readonly selected = computed(() => this.holidays().find((h) => h.id === this.selectedId()) ?? null);
  readonly mode = signal<Mode>('view');
  readonly form = signal<HolidayForm>(this.formOf(this.selected()));
  readonly tried = signal(false);
  readonly bottomTab = signal<BottomTab>('Applicability');

  readonly errors = computed(() => {
    const f = this.form();
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Holiday name is required';
    if (!f.date) e['date'] = 'Holiday date is required';
    else if (this.holidays().some((h) => h.date === f.date && this.inCountry(h) && h.name.toLowerCase() === f.name.trim().toLowerCase() && (this.mode() === 'new' || h.id !== this.selectedId()))) e['name'] = 'This holiday already exists on that date';
    if (!f.type) e['type'] = 'Select a type';
    if (!f.applicableTo.length) e['applicableTo'] = 'Select at least one';
    return e;
  });

  readonly assignments = computed(() => {
    const s = this.selected();
    if (!s) return [];
    return this.store.calendars().filter((c) => s.calendars.includes(c.code));
  });

  // ---- mini calendar ----
  readonly mini = signal(this.monthOf(this.selected()?.date ?? (this.store.api ? today() : sampleDay(-222))));
  readonly miniLabel = computed(() => `${MONTH_NAMES[this.mini().month0]!.slice(0, 3)} ${this.mini().year}`);
  readonly miniCells = computed(() => {
    const byDate = new Map(this.yearHolidays().filter((h) => h.status === 'Active').map((h) => [h.date, h]));
    const sel = this.selected();
    const checkedDates = new Set(this.holidays().filter((h) => this.checked().has(h.id)).map((h) => h.date));
    return monthGrid(this.mini().year, this.mini().month0).map((c) => {
      const h = byDate.get(c.key);
      return { ...c, holiday: h ?? null, strong: c.key === sel?.date || checkedDates.has(c.key) };
    });
  });

  constructor() {
    this.store.load();
    if (!this.store.api) return;
    this.store.loadYear(this.year(), () => { if (this.mode() === 'view') this.selectFirst(); });
    effect(() => {
      const list = this.countries();
      untracked(() => { if (!list.includes(this.country())) this.setCountry(list[0] ?? 'India'); });
    });
  }

  /** Holidays of a holiday calendar for no particular region count everywhere */
  private inCountry(h: Holiday): boolean { return !h.country || h.country.toLowerCase() === this.country().toLowerCase(); }

  private formOf(h: Holiday | null): HolidayForm {
    return h ? { name: h.name, date: h.date, type: h.type, applicableTo: [...h.applicableTo], description: h.description } : { name: '', date: '', type: '', applicableTo: [], description: '' };
  }

  private monthOf(date: string): { year: number; month0: number } {
    const d = parseYmd(date);
    return { year: d.getFullYear(), month0: d.getMonth() };
  }

  setYear(y: number): void {
    this.year.set(y);
    this.page.set(1);
    this.mini.set({ year: y, month0: this.mini().month0 });
    if (this.store.api) this.store.loadYear(y, () => { if (this.year() === y) this.selectFirst(); });
    else this.selectFirst();
  }

  setCountry(c: string): void {
    this.country.set(c);
    this.page.set(1);
    this.selectFirst();
  }

  private selectFirst(): void {
    const first = this.yearHolidays()[0];
    if (first) this.select(first); else { this.selectedId.set(''); this.form.set(this.formOf(null)); this.mode.set('view'); }
  }

  setFilter(which: 'search' | 'typeFilter', v: string): void { this[which].set(v); this.page.set(1); }
  setStatus(v: '' | HolidayStatus): void { this.statusFilter.set(v); this.page.set(1); this.filterOpen.set(false); }
  goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.totalPages())); }

  select(h: Holiday): void {
    this.selectedId.set(h.id);
    this.form.set(this.formOf(h));
    this.mode.set('view');
    this.tried.set(false);
    this.confirmDelete.set(false);
    this.menuFor.set(null);
    this.mini.set(this.monthOf(h.date));
    if (this.store.api) this.store.loadAudit(h);
  }

  toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.checked.set(next);
    // Show the checked holiday's month on the overview
    const h = this.holidays().find((x) => x.id === id);
    if (h && next.has(id)) this.mini.set(this.monthOf(h.date));
  }

  toggleAllPage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    for (const h of this.paged()) { if (all) next.delete(h.id); else next.add(h.id); }
    this.checked.set(next);
  }

  toggleMenu(id: string, e: Event): void {
    e.stopPropagation();
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  closeMenus(): void { this.menuFor.set(null); this.filterOpen.set(false); }

  // ---- form ----
  patch(p: Partial<HolidayForm>): void { this.form.set({ ...this.form(), ...p }); }

  toggleApplicable(o: string): void {
    const cur = this.form().applicableTo;
    if (this.store.api && !cur.includes(o)) {
      // "All" already covers the rest: the server takes one or the other
      const all = this.countryAll();
      this.patch({ applicableTo: o === all ? [all] : [...cur.filter((x) => x !== all), o] });
      return;
    }
    this.patch({ applicableTo: cur.includes(o) ? cur.filter((x) => x !== o) : [...cur, o] });
  }

  startEdit(h?: Holiday): void {
    if (h) this.select(h);
    this.mode.set('edit');
    this.menuFor.set(null);
  }

  addHoliday(): void {
    this.view.set('holiday');
    this.form.set({ name: '', date: '', type: 'Public', applicableTo: [this.countryAll()], description: '' });
    this.mode.set('new');
    this.tried.set(false);
    this.confirmDelete.set(false);
  }

  cancel(): void {
    this.form.set(this.formOf(this.selected()));
    this.mode.set('view');
    this.tried.set(false);
  }

  save(): void {
    this.tried.set(true);
    if (Object.keys(this.errors()).length) return;
    const f = this.form();
    if (this.store.api) {
      const isNew = this.mode() === 'new';
      this.store.saveHoliday(isNew ? null : this.selected(), f, this.country(), (id) => {
        this.showSaved(id);
        this.toast.show(isNew ? `Holiday "${f.name.trim()}" added` : 'Holiday saved');
      });
      return;
    }
    const type = f.type as HolidayType;
    const at = nowStamp();
    let saved: Holiday;
    if (this.mode() === 'new') {
      saved = {
        id: nextId(this.holidays().map((h) => h.id), 'HOL-', 4), name: f.name.trim(), date: f.date, type, applicableTo: f.applicableTo,
        country: this.country(), status: 'Active', description: f.description.trim(),
        // Applied to the same calendars as the country's other holidays (default calendar otherwise)
        calendars: [...(this.yearHolidays().find((h) => h.calendars.length)?.calendars ?? this.store.calendars().filter((c) => c.isDefault).map((c) => c.code))],
        audit: [{ at, by: 'Demo Admin', text: 'Holiday created' }]
      };
      this.holidays.set([...this.holidays(), saved]);
      this.toast.show(`Holiday "${saved.name}" added`);
    } else {
      const cur = this.selected()!;
      saved = { ...cur, name: f.name.trim(), date: f.date, type, applicableTo: f.applicableTo, description: f.description.trim(), audit: [{ at, by: 'Demo Admin', text: 'Holiday details updated' }, ...cur.audit] };
      this.holidays.set(this.holidays().map((h) => (h.id === saved.id ? saved : h)));
      this.toast.show('Holiday saved');
    }
    // Keep the saved holiday visible when its date is in another year
    if (!saved.date.startsWith(String(this.year()))) this.year.set(parseYmd(saved.date).getFullYear());
    const idx = this.filtered().findIndex((h) => h.id === saved.id);
    if (idx >= 0) this.page.set(Math.floor(idx / this.pageSize()) + 1);
    this.select(saved);
  }

  /** Selects a holiday the server just saved, on its page of the list */
  private showSaved(id: string): void {
    const saved = this.holidays().find((h) => h.id === id);
    if (!saved) return;
    this.year.set(parseYmd(saved.date).getFullYear());
    const idx = this.filtered().findIndex((h) => h.id === id);
    if (idx >= 0) this.page.set(Math.floor(idx / this.pageSize()) + 1);
    this.select(saved);
  }

  /** Shows the selected holiday again after the list was reloaded */
  private reselect(): void {
    const cur = this.selected();
    if (cur) this.store.loadAudit(cur); else this.selectFirst();
    this.goPage(this.page());
  }

  duplicate(h: Holiday): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.saveHoliday(null, { ...this.formOf(h), name: `${h.name} (Copy)` }, h.country || this.country(), (id) => {
        this.showSaved(id);
        this.mode.set('edit');
        this.toast.show('Holiday duplicated – adjust the date and save');
      }, h);
      return;
    }
    const copy: Holiday = {
      ...h, id: nextId(this.holidays().map((x) => x.id), 'HOL-', 4), name: `${h.name} (Copy)`, applicableTo: [...h.applicableTo], calendars: [...h.calendars],
      audit: [{ at: nowStamp(), by: 'Demo Admin', text: `Duplicated from ${h.name}` }]
    };
    this.holidays.set([...this.holidays(), copy]);
    this.select(copy);
    this.mode.set('edit');
    this.toast.show('Holiday duplicated – adjust the date and save');
  }

  setStatusOf(h: Holiday, status: HolidayStatus): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.setHolidayStatus([h], status, () => { this.reselect(); this.toast.show(`${h.name} ${status === 'Cancelled' ? 'cancelled' : 'reinstated'}`); });
      return;
    }
    this.holidays.set(this.holidays().map((x) => (x.id === h.id ? { ...x, status, audit: [{ at: nowStamp(), by: 'Demo Admin', text: status === 'Cancelled' ? 'Holiday cancelled' : 'Holiday reinstated' }, ...x.audit] } : x)));
    this.menuFor.set(null);
    this.toast.show(`${h.name} ${status === 'Cancelled' ? 'cancelled' : 'reinstated'}`);
  }

  remove(id: string): void {
    const h = this.holidays().find((x) => x.id === id);
    if (this.store.api) {
      if (!h) return;
      this.confirmDelete.set(false);
      this.menuFor.set(null);
      this.store.deleteHolidays([h], () => {
        const left = new Set(this.checked()); left.delete(id); this.checked.set(left);
        this.reselect();
        this.toast.show(`Holiday "${h.name}" deleted`);
      });
      return;
    }
    this.holidays.set(this.holidays().filter((x) => x.id !== id));
    const next = new Set(this.checked()); next.delete(id); this.checked.set(next);
    this.confirmDelete.set(false);
    this.menuFor.set(null);
    if (this.selectedId() === id) this.selectFirst();
    this.goPage(this.page());
    if (h) this.toast.show(`Holiday "${h.name}" deleted`);
  }

  bulk(action: 'cancel' | 'delete'): void {
    const ids = this.checked();
    if (this.store.api) {
      const picked = this.holidays().filter((h) => ids.has(h.id));
      const done = () => {
        this.toast.show(`${picked.length} holiday(s) ${action === 'delete' ? 'deleted' : 'cancelled'}`);
        this.checked.set(new Set());
        this.reselect();
      };
      if (action === 'delete') this.store.deleteHolidays(picked, done); else this.store.setHolidayStatus(picked, 'Cancelled', done);
      return;
    }
    if (action === 'delete') this.holidays.set(this.holidays().filter((h) => !ids.has(h.id)));
    else this.holidays.set(this.holidays().map((h) => (ids.has(h.id) ? { ...h, status: 'Cancelled' } : h)));
    this.toast.show(`${ids.size} holiday(s) ${action === 'delete' ? 'deleted' : 'cancelled'}`);
    this.checked.set(new Set());
    if (action === 'delete' && ids.has(this.selectedId())) this.selectFirst();
    this.goPage(this.page());
  }

  clearChecked(): void { this.checked.set(new Set()); }

  isLinked(code: string): boolean { return !!this.selected()?.calendars.includes(code); }

  toggleLink(code: string, e: Event): void {
    const h = this.selected();
    if (!h) return;
    const on = h.calendars.includes(code);
    const name = this.store.calendarName(code);
    if (this.store.api) {
      (e.target as HTMLInputElement).checked = on;  // follows once the server has saved it
      this.store.linkHoliday(h, code, !on, () => this.toast.show(`${h.name} ${on ? 'removed from' : 'applied to'} ${name}`));
      return;
    }
    this.holidays.set(this.holidays().map((x) => (x.id === h.id
      ? { ...x, calendars: on ? x.calendars.filter((c) => c !== code) : [...x.calendars, code], audit: [{ at: nowStamp(), by: 'Demo Admin', text: `${on ? 'Unlinked from' : 'Linked to'} ${name}` }, ...x.audit] }
      : x)));
    this.toast.show(`${h.name} ${on ? 'removed from' : 'applied to'} ${name}`);
  }

  // ---- mini calendar ----
  shiftMini(delta: number): void {
    const d = new Date(this.mini().year, this.mini().month0 + delta, 1);
    this.mini.set({ year: d.getFullYear(), month0: d.getMonth() });
  }

  pickMini(h: Holiday | null): void {
    if (!h) return;
    const idx = this.filtered().findIndex((x) => x.id === h.id);
    if (idx >= 0) this.page.set(Math.floor(idx / this.pageSize()) + 1);
    this.select(h);
  }
}
