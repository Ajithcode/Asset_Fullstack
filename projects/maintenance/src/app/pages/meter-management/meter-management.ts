import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { DateScopeService, isMockMode } from 'shared-ui';
import { ApiAssets } from '../../shared/api-assets';
import { apiErrorMessage } from '../../shared/maintenance-api';
import { MeterReadingApi, MeterReadingDto, meterFromLatest, seriesOf, unitOf } from './meter-management.api';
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
/** Row key: asset + meter in api mode, the asset in mock mode */
const keyOf = (m: Pick<Meter, 'key' | 'asset'>) => m.key ?? m.asset;
/** readAt for a chosen day: now for today, else local noon (the API refuses future times) */
const readAtOf = (day: string) => (day === TODAY ? new Date().toISOString() : new Date(`${day}T12:00:00`).toISOString());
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
  private readonly readingsApi = inject(MeterReadingApi);
  private readonly assets = inject(ApiAssets);
  /**
   * api mode: meters are the latest readings of the registered assets (GET /api/meter-readings/latest), the chart is the
   * selected meter's history (GET /api/meter-readings) and new readings are POSTed. The API has no meter record, usage
   * rules or meter tasks, so "Used for" and the task list stay empty and a meter exists once it has a reading.
   */
  protected readonly apiMode = !isMockMode();
  protected readonly keyOf = keyOf;
  readonly loadingMeters = signal(false);
  readonly saving = signal(false);

  readonly crumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Meter Management' }];
  readonly types = METER_TYPES;
  readonly ranges = RANGE_OPTIONS;
  readonly usedForOptions = USED_FOR_OPTIONS;
  readonly statuses: MeterStatus[] = ['Active', 'Due for Reading', 'Overdue', 'Inactive'];

  readonly meters = signal<Meter[]>(SEED_METERS.map((m) => ({ ...m, series: [...m.series] })));
  readonly tasks = signal<MeterTask[]>(SEED_TASKS);
  readonly selectedAsset = signal('AST-0004');

  constructor() {
    if (!this.apiMode) return;
    this.selectedAsset.set('');
    this.assets.ensureLoaded();
    effect(() => {
      const tags = this.assets.items().map((a) => a.tag);
      if (tags.length) this.loadLatest(tags);
    });
  }

  /** GET /latest for the registered assets (in batches of 500, the server's limit). */
  private loadLatest(tags: string[]): void {
    const batches: string[][] = [];
    for (let i = 0; i < tags.length; i += 500) batches.push(tags.slice(i, i + 500));
    this.loadingMeters.set(true);
    forkJoin(batches.map((b) => this.readingsApi.latest(b))).subscribe({
      next: (rows) => {
        const names = new Map(this.assets.items().map((a) => [a.tag, a.name]));
        const meters = rows.flat().map(meterFromLatest).map((m) => ({ ...m, assetName: names.get(m.asset) ?? m.assetName }));
        this.meters.set(meters);
        this.loadingMeters.set(false);
        const first = meters[0];
        if (first && !meters.some((m) => keyOf(m) === this.selectedAsset())) this.select(first);
      },
      error: (e) => {
        this.loadingMeters.set(false);
        this.toast.show(`Could not load meters: ${apiErrorMessage(e)}`);
      }
    });
  }

  /** GET ?assetId&meter: the selected meter's history fills the chart and the last-reading fields. */
  private loadHistory(m: Meter): void {
    this.readingsApi.readings(m.asset, m.meterName).subscribe({
      next: (rows) => this.applyHistory(keyOf(m), rows),
      error: (e) => this.toast.show(`Could not load readings for ${m.asset}: ${apiErrorMessage(e)}`)
    });
  }

  private applyHistory(key: string, rows: MeterReadingDto[]): void {
    const series = seriesOf(rows);
    if (!series.length) return;
    const last = series[series.length - 1];
    const prev = series[series.length - 2] ?? last;
    this.meters.update((list) => list.map((x) => (keyOf(x) === key ? { ...x, series, current: last.value, lastReading: prev.value, lastDate: prev.date } : x)));
  }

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

  readonly selected = computed(() => this.meters().find((m) => keyOf(m) === this.selectedAsset()) ?? null);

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
  protected readonly todayIso = TODAY;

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
    this.selectedAsset.set(keyOf(m));
    this.readingValue = null;
    this.readingError = '';
    if (this.apiMode) this.loadHistory(m);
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
    if (this.readingDate > TODAY) {
      this.readingError = 'The reading date cannot be in the future.';
      return;
    }
    if (this.apiMode) {
      this.saving.set(true);
      this.readingsApi.add({ assetId: m.asset, assetName: m.assetName, meter: m.meterName, value, unit: unitOf(m.type), readAt: readAtOf(this.readingDate) }).subscribe({
        next: () => {
          this.saving.set(false);
          this.readingValue = null;
          this.readingError = '';
          this.loadHistory(m);
          this.toast.show(`Reading ${this.reading(m, value)} recorded for ${m.asset}.`);
        },
        error: (e) => {
          this.saving.set(false);
          this.readingError = apiErrorMessage(e);
        }
      });
      return;
    }
    this.applyReading(keyOf(m), value, this.readingDate);
    this.readingValue = null;
    this.readingError = '';
    this.toast.show(`Reading ${this.reading(m, value)} recorded for ${m.asset}.`);
  }

  /** Sets the current reading and records it in the series (replacing a reading on the same day) */
  private applyReading(key: string, value: number, date: string): void {
    this.meters.update((list) =>
      list.map((m) => {
        if (keyOf(m) !== key) return m;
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
      const posts: ReturnType<MeterReadingApi['add']>[] = [];
      for (const line of text.split(/\r?\n/)) {
        const [meter, raw] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const value = Number(raw);
        const m = this.meters().find((x) => x.asset.toLowerCase() === (meter ?? '').toLowerCase());
        if (!meter || !raw || !Number.isFinite(value)) continue; // header / blank lines
        if (!m || value < m.current) {
          skipped++;
          continue;
        }
        if (this.apiMode) posts.push(this.readingsApi.add({ assetId: m.asset, assetName: m.assetName, meter: m.meterName, value, unit: unitOf(m.type), readAt: readAtOf(TODAY) }));
        else this.applyReading(keyOf(m), value, TODAY);
        applied++;
      }
      if (this.apiMode && posts.length) {
        forkJoin(posts).subscribe({
          next: () => {
            this.toast.show(`Imported ${applied} reading${applied === 1 ? '' : 's'}${skipped ? `, ${skipped} skipped` : ''}.`);
            const tags = this.assets.items().map((a) => a.tag);
            if (tags.length) this.loadLatest(tags);
          },
          error: (e) => this.toast.show(`Import stopped: ${apiErrorMessage(e)}`)
        });
        input.value = '';
        return;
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
    const asset = this.form.asset.trim().toLowerCase();
    // api mode: an asset can have several meters, so only the same asset + meter name is taken
    return this.meters().some((m) => m.asset.toLowerCase() === asset && (!this.apiMode || m.meterName.toLowerCase() === this.form.meterName.trim().toLowerCase()));
  }

  /** api mode: typing a registered asset tag fills the asset name */
  onAssetTag(tag: string): void {
    this.form.asset = tag;
    const a = this.assets.find(tag);
    if (a && !this.form.assetName.trim()) this.form.assetName = a.name;
  }

  readonly assetOptions = this.assets.items;

  saveMeter(): void {
    this.submitted = true;
    const f = this.form;
    if (!f.asset.trim() || this.assetTaken || !f.assetName.trim() || !f.meterName.trim() || f.current === null || f.current < 0) return;
    const current = Number(f.current);
    if (this.apiMode) {
      // The API has no meter record: the meter is created by its first reading
      const assetId = f.asset.trim();
      const meterName = f.meterName.trim();
      this.saving.set(true);
      this.readingsApi.add({ assetId, assetName: f.assetName.trim(), meter: meterName, value: current, unit: unitOf(f.type), readAt: readAtOf(TODAY) }).subscribe({
        next: (r) => {
          this.saving.set(false);
          const meter = { ...meterFromLatest(r), type: f.type, assetName: f.assetName.trim() };
          this.meters.update((list) => [meter, ...list.filter((x) => keyOf(x) !== keyOf(meter))]);
          this.select(meter);
          this.drawerOpen.set(false);
          this.toast.show(`Meter ${meterName} added to ${assetId}.`);
        },
        error: (e) => {
          this.saving.set(false);
          this.toast.show(`Could not add the meter: ${apiErrorMessage(e)}`);
        }
      });
      return;
    }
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
