import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError, mcSaveFile } from '../mc-api';
import { fmtDateTime } from '../current-location/current-location.api';
import {
  McReportsApi,
  ReportCatalogue,
  ReportCatalogueItem,
  ReportDetail,
  ReportOptions,
  ReportPreview,
  ReportRun,
  ReportRunFilters,
  ReportSchedule
} from './mc-reports.api';

/** Icon per report category (decoration only; categories and reports come from the API). */
const CAT_ICONS: Record<string, string> = {
  'Location & Tracking': '📍',
  'Movement & Security': '🚚',
  'Assignment & Custody': '🤝',
  'Usage & Availability': '📊'
};
const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/** yyyy-MM-dd of a UTC instant, for a date input. */
const dayOf = (iso: string | null | undefined): string => (iso ? iso.slice(0, 10) : '');
/** Start / end of a local calendar day as an ISO instant. */
const dayStart = (d: string): string | null => (d ? new Date(`${d}T00:00:00`).toISOString() : null);
const dayEnd = (d: string): string | null => (d ? new Date(`${d}T23:59:59.999`).toISOString() : null);

@Component({
  selector: 'app-mc-reports',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-reports.html',
  styleUrls: ['../mc-shared.css', './mc-reports.css']
})
export class McReports {
  private readonly api = inject(McReportsApi);

  readonly fmtDateTime = fmtDateTime;
  readonly days = DAYS;

  // ---- catalogue (GET /movement-custody-reports) and options ----
  readonly catalogue = signal<ReportCatalogue | null>(null);
  readonly catalogueError = signal('');
  readonly catalogueLoading = signal(false);
  readonly options = signal<ReportOptions | null>(null);
  q = signal('');
  private readonly searchQ = signal('');
  catF = signal('');
  selectedCode = signal('');
  toast = signal('');

  // ---- selected report (GET /movement-custody-reports/{code}) ----
  readonly detail = signal<ReportDetail | null>(null);
  readonly detailError = signal('');
  from = signal('');
  to = signal('');
  site = signal('');
  assetCat = signal('');
  custodian = signal('');

  // ---- preview (POST {code}/preview) and run history (GET runs) ----
  lowerTab = signal<'preview' | 'runs'>('preview');
  readonly preview = signal<ReportPreview | null>(null);
  readonly running = signal(false);
  readonly previewError = signal('');
  readonly exporting = signal('');
  readonly runs = signal<ReportRun[]>([]);
  readonly runsLoading = signal(false);
  readonly runsError = signal('');
  runsScope = signal<'report' | 'all'>('report');
  readonly downloading = signal('');

  private catSub?: Subscription;
  private detailSub?: Subscription;
  private runsSub?: Subscription;
  private previewSub?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().subscribe({ next: (o) => this.options.set(o), error: () => this.options.set(null) });
    effect(() => {
      const search = this.searchQ().trim(), category = this.catF();
      untracked(() => this.loadCatalogue(search, category));
    });
    effect(() => {
      const code = this.selectedCode();
      untracked(() => this.loadDetail(code));
    });
    effect(() => {
      const code = this.selectedCode(), scope = this.runsScope();
      untracked(() => (scope === 'all' || code ? this.loadRuns(scope === 'all' ? '' : code) : this.runs.set([])));
    });
    inject(DestroyRef).onDestroy(() => {
      if (this.searchTimer) clearTimeout(this.searchTimer);
      if (this.toastTimer) clearTimeout(this.toastTimer);
      [this.catSub, this.detailSub, this.runsSub, this.previewSub].forEach((s) => s?.unsubscribe());
    });
  }

  private loadCatalogue(search: string, category: string): void {
    this.catSub?.unsubscribe();
    this.catalogueLoading.set(true);
    this.catSub = this.api.catalogue(search, category).subscribe({
      next: (c) => {
        this.catalogue.set(c);
        this.catalogueError.set('');
        this.catalogueLoading.set(false);
        if (!this.selectedCode() && c.reports.length) this.selectedCode.set(c.reports[0].code);
      },
      error: (err) => {
        this.catalogueError.set(mcError(err, 'Could not load the report catalogue.'));
        this.catalogueLoading.set(false);
      }
    });
  }
  private refreshCatalogue(): void { this.loadCatalogue(this.searchQ().trim(), this.catF()); }

  private loadDetail(code: string): void {
    this.detailSub?.unsubscribe();
    this.previewSub?.unsubscribe();
    this.running.set(false);
    this.detail.set(null);
    this.preview.set(null);
    this.previewError.set('');
    this.detailError.set('');
    if (!code) return;
    this.detailSub = this.api.detail(code).subscribe({
      next: (d) => {
        this.detail.set(d);
        this.from.set(dayOf(d.defaultFrom));
        this.to.set(dayOf(d.defaultTo));
      },
      error: (err) => this.detailError.set(mcError(err, 'Could not load the report.'))
    });
  }
  private loadRuns(code: string): void {
    this.runsSub?.unsubscribe();
    this.runsLoading.set(true);
    this.runsSub = this.api.runs(code, 50).subscribe({
      next: (r) => { this.runs.set(r); this.runsError.set(''); this.runsLoading.set(false); },
      error: (err) => { this.runs.set([]); this.runsError.set(mcError(err, 'Could not load the run history.')); this.runsLoading.set(false); }
    });
  }

  // ---- catalogue view ----
  readonly reports = computed(() => this.catalogue()?.reports ?? []);
  readonly cats = computed(() => this.options()?.reportCategories ?? Object.keys(this.catalogue()?.byCategory ?? {}));
  readonly groups = computed(() => {
    const list = this.reports(), known = this.cats();
    const order = [...known, ...list.map((r) => r.category).filter((c) => !known.includes(c))];
    return [...new Set(order)].map((cat) => ({ cat, items: list.filter((r) => r.category === cat) })).filter((g) => g.items.length);
  });
  catCount(c: string): number { return this.catalogue()?.byCategory[c] ?? 0; }
  readonly kpis = computed(() => {
    const c = this.catalogue(), n = (v: number | undefined): string => (c && v !== undefined ? String(v) : '–');
    return [
      { label: 'Reports in Catalogue', value: n(c?.reportsInCatalogue), tone: 'purple' },
      { label: 'Scheduled', value: n(c?.scheduled), tone: 'green' },
      { label: 'On Demand', value: n(c?.onDemand), tone: 'amber' },
      { label: 'Generated Today', value: n(c?.generatedToday), tone: 'blue' },
      { label: 'Categories', value: n(c?.categories), tone: 'lilac' }
    ];
  });
  icon(category: string): string { return CAT_ICONS[category] ?? '📄'; }

  /** The selected report: from the (latest) catalogue, else from its details when a search hides it. */
  readonly sel = computed<ReportCatalogueItem | null>(() => {
    const code = this.selectedCode(), d = this.detail();
    return this.reports().find((r) => r.code === code) ?? (d && d.report.code === code ? d.report : null);
  });
  readonly applies = computed(() => {
    const f = this.detail()?.filters ?? [];
    return { date: f.includes('From'), site: f.includes('Site'), cat: f.includes('Asset Category'), cust: f.includes('Custodian') };
  });

  onSearch(v: string): void {
    this.q.set(v);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.searchQ.set(v), 300);
  }
  pick(code: string): void {
    this.selectedCode.set(code);
    this.lowerTab.set('preview');
  }
  clearFilters(): void {
    const d = this.detail();
    this.site.set(''); this.assetCat.set(''); this.custodian.set('');
    this.from.set(dayOf(d?.defaultFrom)); this.to.set(dayOf(d?.defaultTo));
  }
  private filters(): ReportRunFilters {
    const a = this.applies();
    return {
      from: a.date ? dayStart(this.from()) : null,
      to: a.date ? dayEnd(this.to()) : null,
      siteId: a.site ? this.site() || null : null,
      category: a.cat ? this.assetCat() || null : null,
      custodian: a.cust ? this.custodian() || null : null
    };
  }

  /** POST /movement-custody-reports/{code}/preview */
  run(): void {
    const r = this.sel();
    if (!r || this.running()) return;
    this.previewSub?.unsubscribe();
    this.running.set(true);
    this.previewError.set('');
    this.lowerTab.set('preview');
    this.previewSub = this.api.preview(r.code, this.filters()).subscribe({
      next: (p) => { this.preview.set(p); this.running.set(false); },
      error: (err) => { this.running.set(false); this.preview.set(null); this.previewError.set(mcError(err, `${r.name} could not be generated.`)); }
    });
  }
  summaryEntries(p: ReportPreview): { k: string; v: string }[] {
    return Object.entries(p.summary ?? {}).map(([k, v]) => ({ k, v }));
  }

  /** GET /movement-custody-reports/{code}/export?format=… (recorded by the service as a run). */
  exportAs(format: string): void {
    const r = this.sel();
    if (!r || this.exporting()) return;
    this.exporting.set(format);
    this.api.export(r.code, format, this.filters()).subscribe({
      next: (res) => {
        const ext = format.toLowerCase() === 'excel' ? 'xlsx' : format.toLowerCase();
        if (res.body) mcSaveFile(res.body, res.headers.get('Content-Disposition'), `${r.code}.${ext}`);
        this.exporting.set('');
        this.flash(`${r.name} exported as ${format}.`);
        this.refreshCatalogue();
        this.loadRuns(this.runsScope() === 'all' ? '' : r.code);
      },
      error: (err) => { this.exporting.set(''); this.flash(mcError(err, 'Export failed.')); }
    });
  }

  /** GET /movement-custody-reports/runs/{id}/download */
  download(run: ReportRun): void {
    if (!run.downloadable || this.downloading()) return;
    this.downloading.set(run.id);
    this.api.downloadRun(run.id).subscribe({
      next: (res) => {
        if (res.body) mcSaveFile(res.body, res.headers.get('Content-Disposition'), run.fileName);
        this.downloading.set('');
      },
      error: (err) => { this.downloading.set(''); this.flash(mcError(err, 'Download failed.')); }
    });
  }
  runPeriod(run: ReportRun): string {
    return run.from || run.to ? `${fmtDateTime(run.from)} – ${fmtDateTime(run.to)}` : 'Snapshot';
  }
  runFilters(run: ReportRun): string {
    return [this.siteName(run.siteId), run.category, this.custodianName(run.custodian)].filter(Boolean).join(' · ') || 'All';
  }
  siteName(id: string | null | undefined): string {
    if (!id) return '';
    return this.options()?.sites.find((s) => s.id === id)?.name ?? id;
  }
  custodianName(id: string | null | undefined): string {
    if (!id) return '';
    return this.options()?.custodians.find((c) => c.id === id)?.name ?? id;
  }

  // ---- schedule dialog: GET / PUT /movement-custody-reports/{code}/schedule ----
  readonly scheduleOpen = signal(false);
  readonly schedule = signal<ReportSchedule | null>(null);
  readonly scheduleLoading = signal(false);
  readonly scheduleSaving = signal(false);
  readonly scheduleError = signal('');
  sFrequency = signal('');
  sTime = signal('');
  sDayOfWeek = signal('');
  sDayOfMonth = signal<number | null>(null);
  sFormats = signal<string[]>([]);
  sRecipients = signal('');
  sSite = signal('');
  sCategory = signal('');
  sCustodian = signal('');
  sEnabled = signal(true);
  readonly monthDays = Array.from({ length: 28 }, (_, i) => i + 1);

  openSchedule(): void {
    const r = this.sel();
    if (!r) return;
    this.scheduleOpen.set(true);
    this.scheduleError.set('');
    this.schedule.set(null);
    this.scheduleLoading.set(true);
    this.api.schedule(r.code).subscribe({
      next: (s) => {
        this.schedule.set(s);
        this.sFrequency.set(s.frequency);
        this.sTime.set(s.time);
        this.sDayOfWeek.set(s.dayOfWeek ?? '');
        this.sDayOfMonth.set(s.dayOfMonth);
        this.sFormats.set([...s.formats]);
        this.sRecipients.set(s.recipients.join(', '));
        this.sSite.set(s.siteId ?? '');
        this.sCategory.set(s.category ?? '');
        this.sCustodian.set(s.custodian ?? '');
        this.sEnabled.set(s.enabled);
        this.scheduleLoading.set(false);
      },
      error: (err) => { this.scheduleLoading.set(false); this.scheduleError.set(mcError(err, 'Could not load the schedule.')); }
    });
  }
  closeSchedule(): void { this.scheduleOpen.set(false); }
  toggleFormat(f: string): void {
    this.sFormats.update((fs) => (fs.includes(f) ? fs.filter((x) => x !== f) : [...fs, f]));
  }
  saveSchedule(): void {
    const r = this.sel();
    if (!r || !this.schedule() || this.scheduleSaving()) return;
    const frequency = this.sFrequency();
    if (frequency === 'Weekly' && !this.sDayOfWeek()) { this.scheduleError.set('Choose the day of the week.'); return; }
    if (frequency === 'Monthly' && !this.sDayOfMonth()) { this.scheduleError.set('Choose the day of the month.'); return; }
    if (!this.sFormats().length) { this.scheduleError.set('Choose at least one format.'); return; }
    this.scheduleSaving.set(true);
    this.scheduleError.set('');
    this.api.updateSchedule(r.code, {
      frequency,
      time: this.sTime(),
      dayOfWeek: frequency === 'Weekly' ? this.sDayOfWeek() : null,
      dayOfMonth: frequency === 'Monthly' ? this.sDayOfMonth() : null,
      formats: this.sFormats(),
      recipients: this.sRecipients().split(/[,;\s]+/).map((v) => v.trim()).filter(Boolean),
      // An empty string clears the filter (null would keep the saved one).
      siteId: this.sSite(),
      category: this.sCategory(),
      custodian: this.sCustodian(),
      enabled: frequency !== 'On Demand' && this.sEnabled()
    }).subscribe({
      next: (s) => {
        this.scheduleSaving.set(false);
        this.scheduleOpen.set(false);
        this.flash(`${r.name}: ${s.label}${s.nextRunAt ? ' · next run ' + fmtDateTime(s.nextRunAt) : ''}.`);
        this.detail.update((d) => (d && d.report.code === r.code ? { ...d, report: { ...d.report, schedule: s } } : d));
        this.refreshCatalogue();
      },
      error: (err) => { this.scheduleSaving.set(false); this.scheduleError.set(mcError(err, 'Could not save the schedule.')); }
    });
  }

  modClass(m: string): string {
    return m.startsWith('Movement') || m.startsWith('Asset Movement') ? 'm1' : m.startsWith('Tracking') || m.startsWith('Location') ? 'm2' : m.startsWith('Check') || m.startsWith('Reservation') || m.startsWith('Availability') ? 'm3' : m.startsWith('People') ? 'm4' : m.startsWith('Alerts') ? 'm5' : 'm0';
  }
  private flash(m: string): void {
    this.toast.set(m);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 3200);
  }
}
