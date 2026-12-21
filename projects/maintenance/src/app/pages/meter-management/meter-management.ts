import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  AirVent, CalendarDays, CircleCheck, Cog, Download, Droplet, Funnel, Gauge, LucideAngularModule, LucideIconData, Package,
  Plus, Search, Snowflake, TrendingUp, TriangleAlert, Truck, Upload, Wrench, X, Zap
} from 'lucide-angular';
import { CartesianChart, ChartSeries, Kpi, MkPageHead, MkKpis, MkToast, RA_COLORS, Toast, dateLabel, downloadCsv, num, toneOf } from '../../kit';
import {
  AssetIcon, METER_TYPES, Meter, MeterKind, MeterStatus, MeterTask, OTHER_METERS, RANGE_OPTIONS, SEED_METERS, SEED_TASKS, TODAY,
  USED_FOR_OPTIONS, buildSeries
} from './meter-management.data';

interface MeterForm {
  asset: string;
  assetName: string;
  meterName: string;
  type: MeterKind;
  current: number | null;
  dailyRate: number | null;
  usedFor: string[];
}

const EMPTY_FORM: MeterForm = { asset: '', assetName: '', meterName: '', type: 'Hour', current: null, dailyRate: null, usedFor: ['Preventive Maintenance'] };

const ASSET_ICONS: Record<AssetIcon, LucideIconData> = {
  chiller: Snowflake, generator: Zap, pump: Cog, compressor: AirVent, vehicle: Truck, other: Package
};
const TASK_ICONS: Record<MeterTask['icon'], LucideIconData> = { wrench: Wrench, filter: Funnel, droplet: Droplet, cog: Cog };

const fmtDate = (iso: string) => dateLabel(new Date(`${iso}T00:00:00`));
const shortDate = (iso: string) => fmtDate(iso).slice(0, 6);

@Component({
  selector: 'mnt-meter-management',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart],
  templateUrl: './meter-management.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './meter-management.css']
})
export class MeterManagementPage {
  private readonly toast = inject(Toast);
  /** Date range chosen in the header: meter readings taken in it (the page's own range also applies). */
  private readonly dateScope = inject(DateScopeService);

  readonly crumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Meter Management' }];
  readonly types = METER_TYPES;
  readonly ranges = RANGE_OPTIONS;
  readonly usedForOptions = USED_FOR_OPTIONS;
  readonly statuses: MeterStatus[] = ['Active', 'Due for Reading', 'Overdue', 'Inactive'];

  readonly meters = signal<Meter[]>(SEED_METERS.map((m) => ({ ...m, series: [...m.series] })));
  readonly tasks = signal<MeterTask[]>(SEED_TASKS);
  readonly selectedAsset = signal('AST-0004');

  // List filters
  readonly query = signal('');
  readonly showFilters = signal(false);
  readonly typeFilter = signal<'' | MeterKind>('');
  readonly statusFilter = signal<'' | MeterStatus>('');

  readonly rangeDays = signal(30);

  readonly kpis = computed<Kpi[]>(() => {
    const list = this.meters();
    const count = (s: MeterStatus) => list.filter((m) => m.status === s).length;
    return [
      { label: 'Total Meters', value: num(OTHER_METERS.total + list.length), icon: Gauge, tone: 'blue' },
      { label: 'Active Meters', value: num(OTHER_METERS.active + count('Active')), icon: CircleCheck, tone: 'green' },
      { label: 'Due for Reading', value: num(OTHER_METERS.due + count('Due for Reading')), icon: CalendarDays, tone: 'amber' },
      { label: 'Overdue', value: num(OTHER_METERS.overdue + count('Overdue')), icon: TriangleAlert, tone: 'red' }
    ];
  });

  readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    const type = this.typeFilter();
    const status = this.statusFilter();
    return this.meters().filter((m) =>
      (!q || [m.asset, m.assetName, m.meterName, m.type].some((v) => v.toLowerCase().includes(q))) &&
      (!type || m.type === type) &&
      (!status || m.status === status)
    );
  });

  readonly selected = computed(() => this.meters().find((m) => m.asset === this.selectedAsset()) ?? null);

  /** Readings in the chosen window: `rangeDays` days back from the latest reading */
  readonly window = computed(() => {
    const m = this.selected();
    return m ? m.series.slice(-(this.rangeDays() + 1)).filter((p) => this.dateScope.matches(p.date)) : [];
  });

  /** Chart points: thinned so every point carries a readable date label */
  readonly chartPoints = computed(() => {
    const pts = this.window();
    const step = Math.max(1, Math.ceil((pts.length - 1) / 10));
    return pts.filter((_, i) => (pts.length - 1 - i) % step === 0);
  });

  readonly chartLabels = computed(() => this.chartPoints().map((p) => shortDate(p.date)));
  readonly chartSeries = computed<ChartSeries[]>(() => [
    { name: this.selected()?.meterName ?? 'Reading', values: this.chartPoints().map((p) => p.value), color: RA_COLORS.purple, type: 'line', area: true }
  ]);

  /** Y axis bounds hugging the readings so growth is visible */
  readonly chartScale = computed(() => {
    const values = this.chartPoints().map((p) => p.value);
    if (!values.length) return { min: 0, max: 1 };
    const lo = Math.min(...values);
    const hi = Math.max(...values);
    const step = Math.pow(10, Math.max(0, Math.floor(Math.log10(Math.max(1, hi - lo)))));
    return { min: Math.max(0, Math.floor(lo / step) * step - step), max: Math.ceil(hi / step) * step + step };
  });
  readonly chartFormat = (v: number) => num(v);

  readonly totalUsage = computed(() => {
    const pts = this.window();
    return pts.length > 1 ? pts[pts.length - 1].value - pts[0].value : 0;
  });
  readonly avgDaily = computed(() => {
    const pts = this.window();
    return pts.length > 1 ? this.totalUsage() / (pts.length - 1) : 0;
  });

  readonly selectedTasks = computed(() => {
    const m = this.selected();
    if (!m) return [];
    return this.tasks()
      .filter((t) => t.asset === m.asset)
      .map((t) => {
        const due = t.lastDone + t.interval;
        const remaining = due - m.current;
        const status = remaining <= 0 ? 'Overdue' : remaining < t.interval * 0.1 ? 'Due Soon' : t.status;
        return { ...t, due, dueDate: this.projectDate(remaining), status, iconData: TASK_ICONS[t.icon] };
      })
      .sort((a, b) => a.due - b.due);
  });

  /** The next maintenance due on the selected meter */
  readonly nextPm = computed(() => this.selectedTasks()[0] ?? null);

  // Add Meter drawer
  readonly drawerOpen = signal(false);
  form: MeterForm = { ...EMPTY_FORM, usedFor: [...EMPTY_FORM.usedFor] };
  submitted = false;

  // Add Reading inline form
  readingValue: number | null = null;
  readingDate = TODAY;
  readingError = '';

  protected readonly Gauge = Gauge;
  protected readonly Plus = Plus;
  protected readonly Upload = Upload;
  protected readonly Download = Download;
  protected readonly Search = Search;
  protected readonly Funnel = Funnel;
  protected readonly Package = Package;
  protected readonly Wrench = Wrench;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CalendarDays = CalendarDays;
  protected readonly TrendingUp = TrendingUp;
  protected readonly X = X;
  protected readonly toneOf = toneOf;
  protected readonly num = num;
  protected readonly fmtDate = fmtDate;

  unit(m: Pick<Meter, 'type'>): string {
    return METER_TYPES.find((t) => t.type === m.type)?.unit ?? '';
  }
  typeLabel(m: Meter): string {
    return METER_TYPES.find((t) => t.type === m.type)?.label ?? m.type;
  }
  /** Reading with its unit: "12,580 h", "245,320 kWh" */
  reading(m: Meter, value = m.current): string {
    return `${num(value)} ${this.unit(m)}`;
  }
  /** The list shows the unit for hour meters only, as in the design ("12,580 h", "245,320") */
  listReading(m: Meter): string {
    return m.type === 'Hour' ? this.reading(m) : num(m.current);
  }
  assetIcon(m: Meter): LucideIconData {
    return ASSET_ICONS[m.icon];
  }

  select(m: Meter): void {
    this.selectedAsset.set(m.asset);
    this.readingValue = null;
    this.readingError = '';
  }

  setRange(days: number): void {
    this.rangeDays.set(Number(days));
  }

  /** Date the meter reaches a value `remaining` units from now at the current average daily usage */
  private projectDate(remaining: number): string {
    const rate = this.avgDaily();
    if (remaining <= 0) return 'Now';
    if (rate <= 0) return '–';
    const d = new Date(`${TODAY}T00:00:00`);
    d.setDate(d.getDate() + Math.ceil(remaining / rate));
    return dateLabel(d);
  }

  // ----- Readings -----

  addReading(): void {
    const m = this.selected();
    if (!m) return;
    const value = Number(this.readingValue);
    if (this.readingValue === null || !Number.isFinite(value)) {
      this.readingError = 'Enter a reading.';
      return;
    }
    if (value < m.current) {
      this.readingError = `Reading cannot be lower than the current ${this.reading(m)}.`;
      return;
    }
    if (!this.readingDate) {
      this.readingError = 'Select the reading date.';
      return;
    }
    this.applyReading(m.asset, value, this.readingDate);
    this.readingValue = null;
    this.readingError = '';
    this.toast.show(`Reading ${this.reading(m, value)} recorded for ${m.asset}.`);
  }

  /** Sets the current reading and records it in the series (replacing a reading on the same day) */
  private applyReading(asset: string, value: number, date: string): void {
    this.meters.update((list) =>
      list.map((m) => {
        if (m.asset !== asset) return m;
        const series = m.series.filter((p) => p.date !== date);
        series.push({ date, value });
        series.sort((a, b) => a.date.localeCompare(b.date));
        return { ...m, lastReading: m.current, lastDate: m.series[m.series.length - 1]?.date ?? TODAY, current: value, status: m.status === 'Inactive' ? m.status : 'Active', series };
      })
    );
  }

  importReadings(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      let applied = 0;
      let skipped = 0;
      for (const line of text.split(/\r?\n/)) {
        const [meter, raw] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const value = Number(raw);
        const m = this.meters().find((x) => x.asset.toLowerCase() === (meter ?? '').toLowerCase());
        if (!meter || !raw || !Number.isFinite(value)) continue; // header / blank lines
        if (!m || value < m.current) {
          skipped++;
          continue;
        }
        this.applyReading(m.asset, value, TODAY);
        applied++;
      }
      this.toast.show(`Imported ${applied} reading${applied === 1 ? '' : 's'}${skipped ? `, ${skipped} skipped` : ''}.`);
      input.value = '';
    });
  }

  exportCsv(): void {
    downloadCsv(
      'meter-list',
      ['Asset', 'Asset Name', 'Meter Name', 'Type', 'Unit', 'Current Reading', 'Last Reading', 'Last Reading Date', 'Status'],
      this.filtered().map((m) => [m.asset, m.assetName, m.meterName, m.type, this.unit(m), m.current, m.lastReading, m.lastDate, m.status])
    );
  }

  // ----- Add Meter -----

  openDrawer(): void {
    this.form = { ...EMPTY_FORM, usedFor: [...EMPTY_FORM.usedFor] };
    this.submitted = false;
    this.drawerOpen.set(true);
  }

  closeDrawer(): void {
    this.drawerOpen.set(false);
  }

  toggleUsedFor(option: string): void {
    const list = this.form.usedFor;
    this.form.usedFor = list.includes(option) ? list.filter((o) => o !== option) : [...list, option];
  }

  get assetTaken(): boolean {
    return this.meters().some((m) => m.asset.toLowerCase() === this.form.asset.trim().toLowerCase());
  }

  saveMeter(): void {
    this.submitted = true;
    const f = this.form;
    if (!f.asset.trim() || this.assetTaken || !f.assetName.trim() || !f.meterName.trim() || f.current === null || f.current < 0) return;
    const current = Number(f.current);
    const rate = Number(f.dailyRate) || 0;
    const meter: Meter = {
      asset: f.asset.trim().toUpperCase(),
      assetName: f.assetName.trim(),
      icon: 'other',
      meterName: f.meterName.trim(),
      type: f.type,
      current,
      lastReading: current,
      lastDate: TODAY,
      status: 'Active',
      usedFor: f.usedFor.length ? [...f.usedFor] : ['Monitoring only'],
      // Without an expected daily usage the history is just today's reading
      series: rate > 0 ? buildSeries(current, rate) : [{ date: TODAY, value: current }]
    };
    this.meters.update((list) => [meter, ...list]);
    this.select(meter);
    this.drawerOpen.set(false);
    this.toast.show(`Meter ${meter.meterName} added to ${meter.asset}.`);
  }
}
