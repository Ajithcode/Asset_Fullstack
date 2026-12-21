import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowRight,
  ArrowUp,
  ArrowUpDown,
  CalendarDays,
  ChartColumn,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  Clock,
  Download,
  Ellipsis,
  Gauge,
  Info,
  List,
  Plus,
  RefreshCw,
  Search,
  Settings,
  TriangleAlert,
  Upload,
  User
} from 'lucide-angular';
import { SiteScopeService } from 'shared-ui';
import { InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { CalibrationInstrument } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, isoDay, pillClass } from '../shared/insp-utils';
import { CAL_STATUSES, calibrationStatus, certHref, certLabel, daysUntil, statusLabel, statusPill } from './calibration-utils';
import * as XLSX from 'xlsx';
import { InstrumentDetail } from './instrument-detail';
import { CalibrationDrawer, DrawerMode } from './calibration-drawer';
import { ScheduleDialog } from './schedule-dialog';
import { pushToast } from 'shared-ui';

type SortKey = 'name' | 'category' | 'serial' | 'next' | 'status';
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** Calibration Management: instrument register, calibration results, certificates and upcoming calibrations. */
@Component({
  selector: 'app-insp-calibration',
  imports: [FormsModule, RouterLink, LucideAngularModule, InstrumentDetail, CalibrationDrawer, ScheduleDialog],
  templateUrl: './calibration.html',
  styleUrls: ['../shared/insp-page.css', './calibration.css']
})
export class CalibrationPage {
  private readonly api = inject(InspectionApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  private readonly queryCode = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private handledCode: string | null = null;
  readonly icons = {
    ArrowDown, ArrowRight, ArrowUp, ArrowUpDown, CalendarDays, ChartColumn, ChevronLeft, ChevronRight,
    CircleCheck, Clock, Download, Ellipsis, Gauge, Info, List, Plus, RefreshCw, Search, Settings, TriangleAlert, Upload, User
  };
  readonly statusLabel = statusLabel;
  readonly statusPill = statusPill;
  readonly tab = signal<'instruments' | 'schedule'>('instruments');
  readonly fmtDate = fmtDate;
  readonly pillClass = pillClass;
  readonly certHref = certHref;
  readonly certLabel = certLabel;
  readonly statuses = CAL_STATUSES;
  readonly today = isoDay(new Date());
  readonly columns: { key: SortKey; label: string }[] = [
    { key: 'name', label: 'Instrument / Device' },
    { key: 'category', label: 'Category' },
    { key: 'serial', label: 'Serial No.' },
    { key: 'next', label: 'Next Due Date' },
    { key: 'status', label: 'Status' }
  ];

  readonly instruments = this.api.instruments;
  readonly pager = new Pager(6);

  readonly search = signal('');
  readonly statusFilter = signal('');
  readonly categoryFilter = signal('');
  readonly sortKey = signal<SortKey>('name');
  readonly sortDir = signal<1 | -1>(1);
  readonly page = signal(1);
  readonly checked = signal<Set<string>>(new Set());
  readonly activeId = signal<string | null>(null);
  readonly menuId = signal<string | null>(null);
  readonly confirmDeleteId = signal<string | null>(null);
  readonly drawer = signal<{ mode: DrawerMode; instrument: CalibrationInstrument | null } | null>(null);
  readonly scheduleFor = signal<string | null | undefined>(undefined);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  readonly categories = computed(() => [...new Set(this.instruments.items().map((i) => i.category).filter((c): c is string => !!c))].sort());

  readonly people = computed(() => {
    const names = new Set<string>();
    this.instruments.items().forEach((i) => {
      if (i.assignedTo) names.add(i.assignedTo);
      (i.history ?? []).forEach((h) => h.performedBy && names.add(h.performedBy));
    });
    this.api.inspections.items().forEach((i) => i.assignedTo && names.add(i.assignedTo));
    return [...names].sort();
  });

  /** Instruments at the site chosen in the header (those without a location stay visible). */
  readonly scoped = computed(() => this.instruments.items().filter((i) => !i.location || this.siteScope.matches(i.location)));

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.statusFilter();
    const cat = this.categoryFilter();
    const key = this.sortKey();
    const dir = this.sortDir();
    return this.scoped()
      .filter((i) => {
        if (st && this.status(i) !== st) return false;
        if (cat && i.category !== cat) return false;
        if (!q) return true;
        return [i.instrumentName, i.instrumentCode, i.serialNumber, i.category ?? '', i.location].some((v) => (v ?? '').toLowerCase().includes(q));
      })
      .sort((a, b) => this.sortValue(a, key).localeCompare(this.sortValue(b, key), undefined, { numeric: true }) * dir);
  });

  readonly rows = computed(() => {
    const all = this.filtered();
    this.pager.page = Math.min(this.page(), this.pager.pages(all.length));
    return this.pager.slice(all);
  });

  readonly active = computed(() => this.instruments.items().find((i) => i.id === this.activeId()) ?? null);

  readonly kpis = computed(() => {
    const all = this.scoped().map((i) => this.status(i));
    return {
      total: all.length,
      inCal: all.filter((s) => s === 'Valid').length,
      dueSoon: all.filter((s) => s === 'Due Soon').length,
      overdue: all.filter((s) => s === 'Overdue').length,
      oot: all.filter((s) => s === 'Out of Tolerance').length,
      under: all.filter((s) => s === 'Under Calibration').length,
      compliance: all.length ? `${(((all.length - all.filter((s) => s === 'Overdue' || s === 'Out of Tolerance').length) / all.length) * 100).toFixed(1)}%` : '0%'
    };
  });

  /** Calibration Schedule tab: every instrument with a due date, soonest first. */
  readonly schedule = computed(() =>
    this.scoped()
      .filter((i) => !!i.nextDue)
      .sort((a, b) => a.nextDue!.localeCompare(b.nextDue!))
      .map((i) => ({ i, days: daysUntil(i.nextDue, this.today) }))
  );

  readonly upcoming = computed(() =>
    this.scoped()
      .filter((i) => !!i.nextDue && i.nextDue.slice(0, 10) >= this.today)
      .sort((a, b) => a.nextDue!.localeCompare(b.nextDue!))
      .slice(0, 3)
      .map((i) => {
        const d = new Date(`${i.nextDue!.slice(0, 10)}T00:00:00`);
        return { i, day: String(d.getDate()).padStart(2, '0'), month: MONTHS[d.getMonth()] };
      })
  );

  readonly allPageChecked = computed(() => {
    const rows = this.rows();
    const set = this.checked();
    return rows.length > 0 && rows.every((r) => set.has(r.id));
  });

  constructor() {
    this.api.instruments.load();
    this.api.inspections.load();
    // a new header site resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.page.set(1);
        this.checked.set(new Set());
      });
    });
    // Deep link: /inspection/calibration?code=PG-001 selects that instrument and clears filters hiding it.
    effect(() => {
      const code = this.queryCode().get('code');
      const items = this.instruments.items();
      if (!code || code === this.handledCode || !items.length) return;
      const inst = items.find((x) => x.instrumentCode.toLowerCase() === code.toLowerCase());
      if (!inst) return;
      this.handledCode = code;
      if (!this.filtered().includes(inst)) {
        this.search.set('');
        this.statusFilter.set('');
        this.categoryFilter.set('');
      }
      this.activeId.set(inst.id);
      this.page.set(Math.floor(this.filtered().indexOf(inst) / this.pager.size) + 1);
    });
    effect(() => {
      const rows = this.filtered();
      const id = this.activeId();
      const inScope = !!id && this.scoped().some((i) => i.id === id);
      // an instrument outside the header's site is deselected
      if (!inScope && (rows.length > 0 || !!id)) this.activeId.set(rows[0]?.id ?? null);
    });
  }

  status(i: CalibrationInstrument): string {
    return calibrationStatus(i, this.today);
  }

  sortBy(key: SortKey): void {
    if (this.sortKey() === key) this.sortDir.update((d) => (d === 1 ? -1 : 1));
    else {
      this.sortKey.set(key);
      this.sortDir.set(1);
    }
  }

  setFilter(kind: 'search' | 'statusFilter' | 'categoryFilter', value: string): void {
    this[kind].set(value);
    this.page.set(1);
  }

  pageCount(): number {
    return this.pager.pages(this.filtered().length);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  toggleCheck(id: string): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  togglePage(on: boolean): void {
    this.checked.update((s) => {
      const next = new Set(s);
      this.rows().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
      return next;
    });
  }

  toggleMenu(id: string, ev: Event): void {
    ev.stopPropagation();
    this.menuId.update((cur) => (cur === id ? null : id));
  }

  viewAllCalibrations(): void {
    this.search.set('');
    this.statusFilter.set('');
    this.categoryFilter.set('');
    this.sortKey.set('next');
    this.sortDir.set(1);
    this.page.set(1);
  }

  openDrawer(mode: DrawerMode, instrument: CalibrationInstrument | null = null): void {
    this.menuId.set(null);
    this.drawer.set({ mode, instrument });
  }

  openSchedule(id: string | null): void {
    this.menuId.set(null);
    this.scheduleFor.set(id);
  }

  onSaved(i: CalibrationInstrument, message: string): void {
    this.drawer.set(null);
    this.scheduleFor.set(undefined);
    this.activeId.set(i.id);
    this.flash(message);
  }

  askDelete(i: CalibrationInstrument): void {
    this.menuId.set(null);
    this.confirmDeleteId.set(i.id);
  }

  remove(i: CalibrationInstrument): void {
    this.confirmDeleteId.set(null);
    this.instruments.remove(i.id).subscribe({
      next: () => {
        this.checked.update((s) => {
          const next = new Set(s);
          next.delete(i.id);
          return next;
        });
        this.flash('Instrument deleted.');
      },
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  /** Import instruments from a CSV / XLSX file (columns: Instrument ID, Instrument Name, Category, Serial No., Location, Range, Unit, Tolerance, Interval, Provider, Next Due). */
  async importFile(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    let rows: Record<string, unknown>[];
    try {
      const wb = XLSX.read(await file.arrayBuffer(), { type: 'array', cellDates: false });
      const sheet = wb.Sheets[wb.SheetNames[0] ?? ''];
      rows = sheet ? XLSX.utils.sheet_to_json<Record<string, unknown>>(sheet, { defval: '' }) : [];
    } catch {
      return this.flash('Could not read the file. Use a CSV or XLSX file.');
    }
    const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
    const records = rows
      .map((raw) => {
        const r = new Map(Object.entries(raw).map(([k, v]) => [norm(k), String(v ?? '').trim()]));
        const get = (...keys: string[]) => keys.map((k) => r.get(k)).find((v) => !!v) ?? '';
        const name = get('instrumentname', 'name', 'instrument', 'device');
        if (!name) return null;
        return {
          instrumentCode: get('instrumentid', 'code', 'id'),
          instrumentName: name,
          category: get('category'),
          serialNumber: get('serialno', 'serialnumber', 'serial'),
          location: get('location'),
          range: get('range'),
          unit: get('unit'),
          tolerance: get('tolerance'),
          intervalMonths: Number(get('interval', 'intervalmonths')) || 12,
          provider: get('provider'),
          nextDue: get('nextdue', 'nextduedate') || null,
          certificate: '',
          lastResult: '',
          results: [],
          history: [],
          status: 'Valid'
        } as Partial<CalibrationInstrument>;
      })
      .filter((x): x is Partial<CalibrationInstrument> => !!x);
    if (!records.length) return this.flash('No instruments found. The file needs an "Instrument Name" column.');
    let ok = 0;
    for (const rec of records) {
      this.instruments.save(rec).subscribe({
        next: () => {
          if (++ok === records.length) this.flash(`Imported ${ok} instrument${ok === 1 ? '' : 's'}.`);
        },
        error: (e) => this.flash(apiErrorMessage(e))
      });
    }
  }

  export(): void {
    const set = this.checked();
    const source = set.size ? this.instruments.items().filter((i) => set.has(i.id)) : this.filtered();
    const rows = source.map((i) => ({
      'Instrument ID': i.instrumentCode,
      Instrument: i.instrumentName,
      'Serial Number': i.serialNumber,
      Location: i.location,
      Range: i.range,
      Tolerance: i.tolerance,
      'Interval (months)': i.intervalMonths,
      Provider: i.provider,
      'Last Calibration': i.lastCalibration ?? '',
      'Next Due': i.nextDue ?? '',
      'Last Result': i.lastResult,
      Category: i.category ?? '',
      Status: this.statusLabel(this.status(i)),
      Certificate: certLabel(i.certificate)
    }));
    if (!rows.length) return this.flash('No instruments to export.');
    downloadCsv(`calibration-instruments-${this.today}.csv`, rows);
  }

  flash(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }

  private sortValue(i: CalibrationInstrument, key: SortKey): string {
    switch (key) {
      case 'name':
        return i.instrumentName ?? '';
      case 'category':
        return i.category ?? '';
      case 'serial':
        return i.serialNumber ?? '';
      case 'next':
        return i.nextDue ?? '9999';
      case 'status':
        return this.status(i);
    }
  }
}
