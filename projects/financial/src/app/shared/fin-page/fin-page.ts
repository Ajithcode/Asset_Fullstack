import { Component, ElementRef, OnInit, ViewChild, effect, inject, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  ArrowUpDown, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Download, EllipsisVertical, Eye, FileSpreadsheet, FileText,
  House, LayoutGrid, List, LucideAngularModule, Paperclip, Pencil, Play, Plus, Search, Trash2, Upload, X
} from 'lucide-angular';
import { DateScopeService, FINANCIAL_BASE_PATH, FINANCIAL_MENU, SiteScopeService } from 'shared-ui';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, RA_SERIES_COLORS, compactNumber } from '../charts';
import {
  downloadCsv, formatCell, isNumericType, parseCsv, signTone, slugify, statusTone, sumBy, toNumber, todayLabel
} from '../fin-format';
import { CellValue, Column, FinPageConfig, KvField, LayoutRow, Register, Row, TableCol, Tone, Widget, WidgetDef } from '../fin.models';
import { FinStore, ReportRun, ReportSchedule } from '../fin-store';
import {
  ApiDepreciationSchedule, ApiGroups, ApiHistory, ApiReportRun, FIN_LIVE, FIN_SETTINGS_SLUG, FinApi, displayRow, finApiError, finBlobError, isoDay, liveKpis, saveBlob, stampOf
} from '../fin-api';
import { fillLiveWidget } from '../fin-live-widgets';
import { FIN_PAGES, finPage } from '../../pages';

interface ResolvedRow {
  cols: string;
  cells: Widget[][];
}

interface GroupRow {
  name: string;
  count: number;
  sums: number[];
  share: number;
}

type Drawer =
  | { kind: 'row'; mode: 'add' | 'edit'; original: Row | null; values: Record<string, string>; error: string }
  | { kind: 'schedule'; values: Record<string, string>; error: string }
  | { kind: 'preview'; run: ReportRun }
  | { kind: 'history'; id: string; items: ApiHistory[] | null; error: string };

/** Api builds: a backend report run as the history tables show it */
function runOf(r: ApiReportRun): ReportRun {
  return {
    id: r.id, name: r.name, period: r.period, generatedOn: stampOf(r.generatedOn), generatedBy: r.generatedBy ?? '', format: r.format, slug: r.slug,
    status: r.status, recordCount: r.recordCount, error: r.error
  };
}

const PAGE_SIZES = [5, 10, 25, 50];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/**
 * One Financial sub module page, drawn from its FinPageConfig (route data `config`):
 * header, key figures, tabs, the register (search, filters, sort, paging, list / card view,
 * add / edit / delete, CSV import / export) and the widgets around it.
 */
@Component({
  selector: 'fin-page',
  imports: [FormsModule, RouterLink, NgTemplateOutlet, LucideAngularModule, CartesianChart, DonutChart],
  templateUrl: './fin-page.html',
  styleUrls: ['../fin-base.css', './fin-page.css']
})
export class FinPage implements OnInit {
  private readonly route = inject(ActivatedRoute);
  readonly store = inject(FinStore);
  /** Date range chosen in the header: filters registers with a `dateKey` and the report history */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);
  private slug = '';
  private loadedSite = '';

  @ViewChild('importInput') importInput?: ElementRef<HTMLInputElement>;

  readonly icons = {
    ArrowUpDown, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Download, EllipsisVertical, Eye, FileSpreadsheet, FileText,
    House, LayoutGrid, List, Paperclip, Pencil, Play, Plus, Search, Trash2, Upload, X
  };
  readonly basePath = FINANCIAL_BASE_PATH;
  readonly pageSizes = PAGE_SIZES;
  readonly fmt = formatCell;
  readonly statusTone = statusTone;
  readonly signTone = signTone;
  readonly compact = compactNumber;
  readonly pctFormat = (v: number) => `${Math.round(v)}%`;

  config!: FinPageConfig;
  reg: Register | null = null;
  rows: Row[] = [];

  tab = 0;
  period = '';
  search = '';
  filterValues: Record<string, string> = {};
  filterOptions: Record<string, string[]> = {};
  sortKey = '';
  sortDir: 1 | -1 = 1;
  page = 1;
  pageSize = 10;
  view: 'list' | 'grid' = 'list';
  checked = new Set<string>();
  selectedId: string | null = null;
  menuId: string | null = null;
  confirmId: string | null = null;
  confirmBulk = false;

  filtered: Row[] = [];
  paged: Row[] = [];
  layout: ResolvedRow[] = [];
  drawer: Drawer | null = null;
  toast = '';
  private toastTimer: ReturnType<typeof setTimeout> | null = null;

  // Custom report builder
  builderSlug = '';
  builderCols = new Set<string>();

  // ===== Api builds: everything below is read from / written to the Financial service =====
  readonly live = FIN_LIVE;
  private readonly api = inject(FinApi);
  /** The screen is being read */
  loading = false;
  /** Why the screen could not be read (shown above the register) */
  loadError = '';
  /** Why rows can't be added / changed / deleted on this screen (null = they can) */
  refusals: { add: string | null; edit: string | null; remove: string | null } = { add: null, edit: null, remove: null };
  private liveRuns: ReportRun[] = [];
  liveSchedules: ReportSchedule[] = [];
  private readonly groupCache = new Map<string, ApiGroups | 'loading'>();
  private readonly previewCache = new Map<string, { cols: Column[]; rows: Row[] }>();
  private deprSchedule: ApiDepreciationSchedule | null = null;
  private deprMethod: string | null = null;
  private liveSummary: Record<string, unknown> | null = null;
  private liveCurrency = 'INR';
  private livePeriod = '';
  /** The service's warning about amounts in a currency without an exchange rate (shown in the banner area) */
  currencyWarning = '';
  private fetchSeq = 0;

  constructor() {
    // New header date range: back to page 1, untick rows out of range, and redraw the register and widgets
    effect(() => {
      this.dateScope.value();
      const site = this.siteScope.selected();
      untracked(() => {
        if (!this.config) return;
        // New header site: rebuild the page (KPIs, charts, register) for that site
        if (site !== this.loadedSite) this.load();
        // Api builds: the service picks the rows and works out the figures for the new range
        else if (this.live) this.fetchScreen();
        this.page = 1;
        const inScope = new Set(this.scopedRows.map((r) => this.idOf(r)));
        this.checked = new Set([...this.checked].filter((id) => inScope.has(id)));
        this.refresh();
      });
    });
  }

  ngOnInit(): void {
    this.slug = (this.route.snapshot.data['config'] as FinPageConfig).slug;
    this.load();
    this.period = this.config.period?.options[0] ?? '';
    this.builderSlug = Object.keys(FIN_PAGES).find((s) => FIN_PAGES[s].register) ?? '';
    this.resetBuilderCols();
    this.refresh();
    if (this.live && this.allWidgets().some((w) => w.type === 'history' || w.type === 'schedules')) this.loadReports();
  }

  /**
   * The page for the site chosen in the header (rebuilt from the sample ledger), with its register rows.
   * Api builds: the page's layout only (its ledger is empty); rows and key figures come from GET /api/financial/{slug}.
   */
  private load(): void {
    const site = this.siteScope.selected();
    this.loadedSite = site;
    this.config = finPage(this.slug, site) ?? FIN_PAGES[this.slug];
    this.reg = this.config.register ?? null;
    if (this.live) {
      // Own copies: the service's figures and choices are written into them
      this.config = { ...this.config, kpis: this.config.kpis.map((k) => ({ ...k })) };
      if (this.reg) this.reg = { ...this.reg, columns: this.reg.columns.map((c) => ({ ...c })) };
    }
    this.rows = [];
    this.selectedId = null;
    this.checked = new Set();
    if (this.reg && !this.live) {
      this.rows = this.store.rows(this.storeKey(this.slug), this.reg);
      this.selectedId = this.rows.length ? this.idOf(this.rows[0]) : null;
    }
    if (this.live) this.fetchScreen();
  }

  // ===== Api builds: reading the screen =====

  /** Site and date range of the header, as the service takes them (All Dates: period=all, the widest range the service has) */
  private scopeQuery(): Record<string, string | undefined> {
    const site = this.siteScope.selected();
    const range = this.dateScope.range();
    return {
      site: site && site !== 'all' ? site : undefined,
      from: range ? isoDay(new Date(range[0])) : undefined,
      to: range ? isoDay(new Date(range[1] - 1)) : undefined,
      period: range ? undefined : 'all'
    };
  }

  /** GET /api/financial/{slug}: the register rows (all of them, searched / sorted / paged here), filter choices, form choices, refusals and key figures */
  private fetchScreen(): void {
    const seq = ++this.fetchSeq;
    this.loading = true;
    this.loadError = '';
    this.groupCache.clear();
    this.api.screen(this.slug, { ...this.scopeQuery(), pageSize: 5000 }).subscribe({
      next: (res) => {
        if (seq !== this.fetchSeq) return;
        this.loading = false;
        this.refusals = res.refusals ?? { add: null, edit: null, remove: null };
        this.config = { ...this.config, kpis: liveKpis(this.slug, res.summary, res.currency, this.config.kpis) };
        this.liveSummary = res.summary ?? null;
        this.liveCurrency = res.currency || 'INR';
        this.livePeriod = res.period?.label ?? '';
        // Amounts in a currency without an exchange rate are left out of every figure
        const missing = (Array.isArray(res.unconverted) ? res.unconverted : []) as { currency: string; count: number }[];
        this.currencyWarning = missing.length
          ? `Some amounts are left out of the figures because there is no exchange rate for them: ${missing.map((u) => `${u.count} in ${u.currency}`).join(', ')}.`
          : '';
        if (this.reg) {
          // Choices of the form as the service checks them
          for (const f of res.fields ?? []) {
            const col = this.reg.columns.find((c) => c.key === f.key);
            if (col && f.options?.length) col.options = f.options;
          }
          this.rows = (res.rows ?? []).map((r) => displayRow(r, this.reg!.columns));
          if (!this.selectedId || !this.rows.some((r) => this.idOf(r) === this.selectedId)) this.selectedId = this.rows.length ? this.idOf(this.rows[0]) : null;
          if (res.total > this.rows.length) this.notify(`Showing the first ${this.rows.length.toLocaleString('en-US')} of ${res.total.toLocaleString('en-US')} records`);
        }
        this.refresh();
        this.loadDepreciationSchedule();
      },
      error: (err) => {
        if (seq !== this.fetchSeq) return;
        this.loading = false;
        this.loadError = finApiError(err, 'The figures could not be loaded.');
        this.rows = [];
        this.refresh();
      }
    });
  }

  /** The key the service knows a row by (`key`, else the register's key field) */
  private keyOf(row: Row): string {
    return String(row['key'] ?? this.idOf(row));
  }

  /** Values the form sends: computed and form-less columns are left out (the service ignores them anyway); on edit, emptied fields go as null */
  private bodyOf(row: Row, edit: boolean): Record<string, unknown> {
    const body: Record<string, unknown> = {};
    for (const c of this.formColumns) {
      const v = row[c.key];
      if (v === '' || v === null || v === undefined) {
        if (edit) body[c.key] = null;
        continue;
      }
      body[c.key] = v;
    }
    return body;
  }

  /** Puts a row the service returned in place of the one it replaces (or first, when new) */
  private placeRow(raw: Record<string, unknown>, replaces: Row | null): Row {
    const row = displayRow(raw, this.reg?.columns ?? []);
    if (replaces) this.rows = this.rows.map((r) => (r === replaces ? row : r));
    else this.rows = [row, ...this.rows];
    return row;
  }

  // ===== Api builds: depreciation method schedule =====

  /** GET depreciation-method/schedule for the selected method (most valuable asset, as the service picks it) */
  private loadDepreciationSchedule(): void {
    if (!this.live || this.slug !== 'depreciation-method') return;
    const method = this.selected ? this.keyOf(this.selected) : '';
    if (method === this.deprMethod && this.deprSchedule) return;
    this.deprMethod = method;
    const site = this.scopeQuery()['site'];
    this.api.depreciationSchedule({ method: method || undefined, site }).subscribe({
      next: (s) => {
        if (this.deprMethod !== method) return;
        this.deprSchedule = s;
        this.layout = this.resolve(this.layoutForTab());
        if (s.problem) this.notify(s.problem);
      },
      error: (err) => {
        if (this.deprMethod !== method) return;
        this.deprSchedule = null;
        this.layout = this.resolve(this.layoutForTab());
        this.notify(finApiError(err, 'The depreciation schedule could not be loaded.'));
      }
    });
  }

  /** Api builds: the preview chart and schedule table of Depreciation Method drawn from the service's schedule */
  private liveWidget(w: Widget): Widget {
    if (!this.live) return w;
    // Charts, breakdowns and detail panels from the screen's summary and the selected row
    w = fillLiveWidget(w, { slug: this.slug, summary: this.liveSummary, currency: this.liveCurrency, periodLabel: this.livePeriod, row: this.selected });
    if (this.slug !== 'depreciation-method') return w;
    const s = this.deprSchedule;
    const ys = s?.years ?? [];
    const asset = s ? `${s.assetId}${s.assetName ? ` (${s.assetName})` : ''}` : '-';
    if (w.id === 'preview' && w.type === 'combo') {
      return {
        ...w, title: `Depreciation Preview – ${asset}`, labels: ys.map((y) => String(y.year)),
        series: w.series.map((x, i) => ({ ...x, values: ys.map((y) => (i === 0 ? y.depreciation : y.closing)) }))
      };
    }
    if (w.id === 'schedule' && w.type === 'table') {
      const last = ys[ys.length - 1];
      return {
        ...w, title: `Depreciation Schedule – ${asset}${s ? ` (${s.method})` : ''}`,
        rows: ys.map((y) => [String(y.year), y.opening, y.depreciation, y.accumulated, y.closing]),
        total: last ? [`Total (${ys.length} Years)`, null, last.accumulated, last.accumulated, last.closing] : undefined
      };
    }
    return w;
  }

  // ===== Api builds: report runs and schedules =====

  private loadReports(): void {
    this.api.reportRuns().subscribe({
      next: (runs) => (this.liveRuns = runs.map(runOf)),
      error: (err) => this.notify(finApiError(err, 'The report history could not be loaded.'))
    });
    this.api.schedules().subscribe({
      next: (list) => (this.liveSchedules = list.map((s) => ({
        id: s.id, name: s.name, frequency: s.frequency, recipients: (s.recipients ?? []).join(', '), format: s.format, nextRun: stampOf(s.nextRun)
      }))),
      error: (err) => this.notify(finApiError(err, 'The scheduled reports could not be loaded.'))
    });
  }

  /** POST reports/runs, then downloads the generated file */
  private generate(body: { name: string; slug?: string; columns?: string[]; keys?: string[]; groupBy?: string; format?: string }, done: string): void {
    const q = this.scopeQuery();
    this.api.runReport({ format: 'CSV', ...body, site: q['site'], from: q['from'], to: q['to'] }).subscribe({
      next: (r) => {
        const run = runOf(r);
        this.liveRuns = [run, ...this.liveRuns];
        if (r.status && /fail/i.test(r.status)) {
          this.notify(r.error || `${r.name} failed`);
          return;
        }
        this.downloadRun(run);
        this.notify(done);
      },
      error: (err) => this.notify(finApiError(err, 'The report could not be generated.'))
    });
  }

  /** The schedules table: the service's schedules in api builds */
  get schedulesList(): ReportSchedule[] {
    return this.live ? this.liveSchedules : this.store.schedules;
  }

  openPreview(run: ReportRun): void {
    this.drawer = { kind: 'preview', run };
    if (!this.live || !run.id || this.previewCache.has(run.id)) return;
    const id = run.id;
    this.api.reportPreview(id).subscribe({
      next: (p) => {
        const cols: Column[] = (p.columns ?? []).map((label, i) => ({ key: `c${i}`, label }));
        const rows: Row[] = (p.rows ?? []).map((r) => Object.fromEntries(r.map((v, i) => [`c${i}`, v])));
        this.previewCache.set(id, { cols, rows });
      },
      error: (err) => this.notify(finApiError(err, 'The preview could not be loaded.'))
    });
  }

  // ===== Api builds: history and restore =====

  /** GET {slug}/history?key=: who changed the row, when and what */
  openHistory(row: Row, ev?: Event): void {
    ev?.stopPropagation();
    this.menuId = null;
    const d: Drawer = { kind: 'history', id: this.idOf(row), items: null, error: '' };
    this.drawer = d;
    this.api.history(this.slug, this.keyOf(row)).subscribe({
      next: (items) => (d.items = items),
      error: (err) => {
        d.items = [];
        d.error = finApiError(err, 'The history could not be loaded.');
      }
    });
  }

  /** "field: from → to" lines of a history entry */
  historyChanges(h: ApiHistory): string[] {
    const keys = [...new Set([...Object.keys(h.from ?? {}), ...Object.keys(h.to ?? {})])];
    const show = (v: unknown) => (v === null || v === undefined || v === '' ? '–' : typeof v === 'object' ? JSON.stringify(v) : String(v));
    return keys.map((k) => `${this.reg?.columns.find((c) => c.key === k)?.label ?? k}: ${show(h.from?.[k])} → ${show(h.to?.[k])}`);
  }

  historyAt(h: ApiHistory): string {
    return stampOf(h.at);
  }

  /** Rows changed here over values from their source can be reset to the source */
  isAdjusted(row: Row): boolean {
    return this.live && row['origin'] === 'Adjusted';
  }

  /** PUT {slug}/restore/{key} */
  restoreRow(row: Row, ev?: Event): void {
    ev?.stopPropagation();
    this.menuId = null;
    this.api.restoreRow(this.slug, this.keyOf(row)).subscribe({
      next: (raw) => {
        this.placeRow(raw, row);
        this.refresh();
        this.notify(`${this.idOf(row)} reset to its source values`);
      },
      error: (err) => this.notify(finApiError(err, 'The row could not be reset.'))
    });
  }

  /** Api builds: buttons stay hidden where the service refuses the change */
  get canAdd(): boolean {
    return !this.reg?.readOnly && (!this.live || !this.refusals.add);
  }

  get canEdit(): boolean {
    return !this.reg?.readOnly && (!this.live || !this.refusals.edit);
  }

  get canRemove(): boolean {
    return !this.reg?.readOnly && (!this.live || !this.refusals.remove);
  }

  /** Register rows are kept per page and site */
  private storeKey(slug: string): string {
    return `${slug}|${this.siteScope.selected()}`;
  }

  private pageOf(slug: string): FinPageConfig | undefined {
    return finPage(slug, this.siteScope.selected());
  }

  // ===== Derived state =====

  get selected(): Row | null {
    return this.rows.find((r) => this.idOf(r) === this.selectedId) ?? null;
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get rangeText(): string {
    if (!this.filtered.length) return 'Showing 0 of 0';
    const start = (this.page - 1) * this.pageSize + 1;
    const end = Math.min(this.filtered.length, this.page * this.pageSize);
    return `Showing ${start} – ${end} of ${this.filtered.length.toLocaleString('en-US')}`;
  }

  /** Page numbers with gaps (0) for the pager */
  get pages(): number[] {
    const n = this.pageCount;
    if (n <= 7) return Array.from({ length: n }, (_, i) => i + 1);
    const set = new Set([1, 2, n, this.page - 1, this.page, this.page + 1].filter((p) => p >= 1 && p <= n));
    const sorted = [...set].sort((a, b) => a - b);
    const out: number[] = [];
    sorted.forEach((p, i) => {
      if (i && p - sorted[i - 1] > 1) out.push(0);
      out.push(p);
    });
    return out;
  }

  get allChecked(): boolean {
    return this.paged.length > 0 && this.paged.every((r) => this.checked.has(this.idOf(r)));
  }

  get activeTab() {
    return this.config.tabs[this.tab];
  }

  /** Register rows in the header date range (all rows when the register has no `dateKey`) */
  get scopedRows(): Row[] {
    const key = this.reg?.dateKey;
    return key ? this.rows.filter((r) => this.dateScope.matches(String(r[key] ?? ''))) : this.rows;
  }

  /** Report runs generated in the header date range */
  get reportRuns(): ReportRun[] {
    return this.dateScope.filter(this.live ? this.liveRuns : this.store.reportHistory, (r) => r.generatedOn);
  }

  idOf(row: Row): string {
    return String(row[this.reg?.idKey ?? 'id'] ?? '');
  }

  /** Recomputes filters, paging and the widgets that follow the selected row */
  refresh(): void {
    if (this.reg) {
      const reg = this.reg;
      this.filterOptions = {};
      for (const f of reg.filters) {
        this.filterOptions[f.key] = [...new Set(this.rows.map((r) => String(r[f.key] ?? '')).filter(Boolean))].sort();
      }
      const q = this.search.trim().toLowerCase();
      let list = this.scopedRows.filter((r) => {
        if (q && !reg.searchKeys.some((k) => String(r[k] ?? '').toLowerCase().includes(q))) return false;
        return reg.filters.every((f) => !this.filterValues[f.key] || String(r[f.key] ?? '') === this.filterValues[f.key]);
      });
      if (this.sortKey) {
        const col = reg.columns.find((c) => c.key === this.sortKey);
        const numeric = isNumericType(col?.type);
        const isDate = col?.type === 'date' || col?.type === 'datetime';
        list = [...list].sort((a, b) => {
          const x = a[this.sortKey];
          const y = b[this.sortKey];
          const cmp = numeric ? toNumber(x) - toNumber(y) : isDate ? Date.parse(String(x)) - Date.parse(String(y)) : String(x ?? '').localeCompare(String(y ?? ''));
          return cmp * this.sortDir;
        });
      }
      this.filtered = list;
      if (this.page > this.pageCount) this.page = this.pageCount;
      this.paged = list.slice((this.page - 1) * this.pageSize, this.page * this.pageSize);
      // The selected row stays within the header date range
      const inRange = this.scopedRows;
      if (this.selectedId && !inRange.some((r) => this.idOf(r) === this.selectedId)) this.selectedId = inRange.length ? this.idOf(inRange[0]) : null;
    }
    this.layout = this.resolve(this.layoutForTab());
  }

  private layoutForTab(): LayoutRow[] {
    const view = this.activeTab?.view ?? { kind: 'main' };
    if (view.kind === 'layout') return view.rows;
    if (view.kind === 'widgets') {
      const all = this.allWidgets();
      const picked = view.ids.map((id) => all.find((w) => w.id === id)).filter((w): w is Widget => !!w);
      const rows: LayoutRow[] = [];
      for (let i = 0; i < picked.length; i += 2) rows.push({ cols: picked.length - i > 1 ? '1fr 1fr' : '1fr', cells: picked.slice(i, i + 2).map((w) => [w]) });
      return rows;
    }
    if (view.kind === 'main') return this.config.layout;
    return [];
  }

  /** Every widget of the main layout, with pairs opened up */
  private allWidgets(): Widget[] {
    return this.resolve(this.config.layout).flatMap((r) => r.cells.flat()).flatMap((w) => (w.type === 'pair' ? w.items : [w]));
  }

  private resolve(rows: LayoutRow[]): ResolvedRow[] {
    const row = this.selected;
    return rows.map((r) => ({
      cols: r.cols,
      cells: r.cells.map((cell) =>
        cell.map((w: WidgetDef) => (typeof w === 'function' ? w(row, this.scopedRows) : w)).filter((w): w is Widget => !!w).map((w) => this.liveWidget(w))
      )
    }));
  }

  // ===== Register interactions =====

  onSearch(): void {
    this.page = 1;
    this.refresh();
  }

  setFilter(key: string, value: string): void {
    this.filterValues = { ...this.filterValues, [key]: value };
    this.page = 1;
    this.refresh();
  }

  sortBy(col: Column): void {
    if (this.sortKey === col.key) {
      if (this.sortDir === -1) this.sortKey = '';
      else this.sortDir = -1;
    } else {
      this.sortKey = col.key;
      this.sortDir = 1;
    }
    this.refresh();
  }

  goTo(p: number): void {
    if (p < 1 || p > this.pageCount) return;
    this.page = p;
    this.refresh();
  }

  setPageSize(size: number): void {
    this.pageSize = Number(size);
    this.page = 1;
    this.refresh();
  }

  select(row: Row): void {
    this.selectedId = this.idOf(row);
    this.menuId = null;
    this.layout = this.resolve(this.layoutForTab());
    this.loadDepreciationSchedule();
  }

  toggleCheck(row: Row, ev: Event): void {
    ev.stopPropagation();
    const id = this.idOf(row);
    if (this.checked.has(id)) this.checked.delete(id);
    else this.checked.add(id);
  }

  toggleAll(): void {
    const all = this.allChecked;
    this.paged.forEach((r) => (all ? this.checked.delete(this.idOf(r)) : this.checked.add(this.idOf(r))));
  }

  toggleMenu(row: Row, ev: Event): void {
    ev.stopPropagation();
    const id = this.idOf(row);
    this.menuId = this.menuId === id ? null : id;
    this.confirmId = null;
  }

  askDelete(row: Row, ev: Event): void {
    ev.stopPropagation();
    this.confirmId = this.idOf(row);
    this.menuId = null;
  }

  deleteRow(row: Row): void {
    const id = this.idOf(row);
    if (this.live) {
      // DELETE {slug}/rows/{key}
      this.confirmId = null;
      this.api.removeRow(this.slug, this.keyOf(row)).subscribe({
        next: () => {
          this.rows = this.rows.filter((r) => r !== row);
          this.checked.delete(id);
          this.fetchScreen();
          this.notify(`${id} deleted`);
        },
        error: (err) => this.notify(finApiError(err, `${id} could not be deleted.`))
      });
      return;
    }
    this.rows = this.rows.filter((r) => this.idOf(r) !== id);
    this.checked.delete(id);
    this.confirmId = null;
    this.save();
    this.notify(`${id} deleted`);
  }

  deleteChecked(): void {
    const n = this.checked.size;
    if (this.live) {
      // One DELETE per ticked row; the screen is read again once all have answered
      const list = this.rows.filter((r) => this.checked.has(this.idOf(r)));
      this.confirmBulk = false;
      let left = list.length;
      let failed = 0;
      let firstError = '';
      const done = () => {
        if (--left > 0) return;
        this.checked.clear();
        this.fetchScreen();
        this.notify(failed ? `${n - failed} deleted, ${failed} not deleted: ${firstError}` : `${n} record${n === 1 ? '' : 's'} deleted`);
      };
      for (const row of list) {
        this.api.removeRow(this.slug, this.keyOf(row)).subscribe({
          next: done,
          error: (err) => {
            failed++;
            firstError ||= finApiError(err, 'Not allowed.');
            done();
          }
        });
      }
      return;
    }
    this.rows = this.rows.filter((r) => !this.checked.has(this.idOf(r)));
    this.checked.clear();
    this.confirmBulk = false;
    this.save();
    this.notify(`${n} record${n === 1 ? '' : 's'} deleted`);
  }

  private save(): void {
    this.store.set(this.storeKey(this.config.slug), this.rows);
    this.refresh();
  }

  // ===== Cells =====

  get columns(): Column[] {
    return (this.reg?.columns ?? []).filter((c) => !c.hidden);
  }

  cell(row: Row, col: Column): string {
    return formatCell(row[col.key], col.type);
  }

  pillTone(col: Column | TableCol, value: CellValue): Tone {
    return col.pill?.[String(value ?? '')] ?? 'grey';
  }

  numericCol(col: Column | TableCol): boolean {
    return isNumericType(col.type);
  }

  // ===== Add / edit form =====

  get formColumns(): Column[] {
    return (this.reg?.columns ?? []).filter((c) => !c.computed && !c.noForm);
  }

  /** Choices for a select field: configured options, else pill keys, else values already used for a status */
  optionsFor(col: Column): string[] | null {
    if (col.options) return col.options;
    if (col.pill) return Object.keys(col.pill);
    if (col.status) return [...new Set(this.rows.map((r) => String(r[col.key] ?? '')).filter(Boolean))];
    return null;
  }

  inputType(col: Column): string {
    if (col.type === 'date') return 'date';
    if (col.type === 'datetime') return 'datetime-local';
    return isNumericType(col.type) ? 'number' : 'text';
  }

  primary(): void {
    if (this.reg) this.openAdd();
    else if (this.config.primaryTab !== undefined) this.setTab(this.config.primaryTab);
  }

  openAdd(): void {
    if (!this.reg) return;
    const base = this.reg.defaults?.() ?? {};
    const values: Record<string, string> = {};
    for (const c of this.formColumns) values[c.key] = this.toInput(c, base[c.key] ?? (this.optionsFor(c)?.[0] ?? ''));
    this.drawer = { kind: 'row', mode: 'add', original: null, values, error: '' };
  }

  openEdit(row: Row, ev?: Event): void {
    ev?.stopPropagation();
    this.menuId = null;
    const values: Record<string, string> = {};
    for (const c of this.formColumns) values[c.key] = this.toInput(c, row[c.key]);
    this.drawer = { kind: 'row', mode: 'edit', original: row, values, error: '' };
  }

  view$(row: Row, ev: Event): void {
    ev.stopPropagation();
    this.select(row);
    this.notify(`Showing details for ${this.idOf(row)}`);
  }

  private toInput(col: Column, value: CellValue): string {
    if (value === null || value === undefined) return '';
    if (col.type === 'date') {
      const t = Date.parse(String(value));
      if (Number.isNaN(t)) return '';
      const d = new Date(t);
      return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    }
    if (col.type === 'datetime') {
      const t = Date.parse(String(value));
      if (Number.isNaN(t)) return '';
      const d = new Date(t);
      const p = (n: number) => String(n).padStart(2, '0');
      return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
    }
    return String(value);
  }

  private fromInput(col: Column, value: string): CellValue {
    if (col.type === 'date' || col.type === 'datetime') {
      if (!value) return '';
      const [date, time] = value.split('T');
      const [y, m, d] = date.split('-').map(Number);
      const day = `${String(d).padStart(2, '0')} ${MONTHS[m - 1]} ${y}`;
      return col.type === 'datetime' ? `${day} ${time ?? '00:00'}` : day;
    }
    if (isNumericType(col.type)) return value === '' ? null : toNumber(value);
    return value.trim();
  }

  saveRow(): void {
    const d = this.drawer;
    if (!d || d.kind !== 'row' || !this.reg) return;
    const reg = this.reg;
    // Api builds: the service gives new rows their key where the register numbers them, and checks the rest
    const missing = this.formColumns.filter((c) => (c.required || (c.key === reg.idKey && !this.live)) && !String(d.values[c.key] ?? '').trim());
    if (missing.length) {
      d.error = `Fill in ${missing.map((c) => c.label).join(', ')}.`;
      return;
    }
    let row: Row = { ...(d.original ?? {}) };
    for (const c of this.formColumns) row[c.key] = this.fromInput(c, d.values[c.key] ?? '');
    if (this.live) {
      // POST {slug}/rows or PUT {slug}/rows/{key}; dates go as "10 Nov 2026" / "10 Nov 2026 08:30", which the service reads
      d.error = '';
      const call = d.original ? this.api.editRow(this.slug, this.keyOf(d.original), this.bodyOf(row, true)) : this.api.addRow(this.slug, this.bodyOf(row, false));
      call.subscribe({
        next: (raw) => {
          const saved = this.placeRow(raw, d.original);
          this.selectedId = this.idOf(saved);
          this.drawer = null;
          this.notify(d.mode === 'add' ? `${this.idOf(saved)} added` : `${this.idOf(saved)} updated`);
          // Key figures and totals follow the change
          this.fetchScreen();
        },
        error: (err) => (d.error = finApiError(err, 'The record could not be saved.'))
      });
      return;
    }
    if (reg.compute) row = reg.compute(row);
    const id = this.idOf(row);
    const clash = this.rows.some((r) => this.idOf(r) === id && r !== d.original);
    if (clash) {
      d.error = `${id} already exists.`;
      return;
    }
    if (d.original) this.rows = this.rows.map((r) => (r === d.original ? row : r));
    else this.rows = [row, ...this.rows];
    this.selectedId = id;
    this.drawer = null;
    this.save();
    this.notify(d.mode === 'add' ? `${id} added` : `${id} updated`);
  }

  // ===== Import / export =====

  headerAction(a: 'import' | 'export' | 'schedule' | 'report'): void {
    if (a === 'import') this.importInput?.nativeElement.click();
    else if (a === 'export') this.exportPage();
    else if (a === 'schedule') this.openSchedule();
    else {
      const i = this.config.tabs.findIndex((t) => t.view.kind === 'reports' || /report/i.test(t.label));
      if (i >= 0) this.setTab(i);
      else this.exportPage();
    }
  }

  actionLabel(a: string): string {
    return a === 'import' ? 'Import' : a === 'export' ? 'Export' : a === 'schedule' ? 'Schedule' : 'Report';
  }

  actionIcon(a: string) {
    return a === 'import' ? Upload : a === 'export' ? Download : a === 'schedule' ? CalendarDays : FileText;
  }

  exportPage(): void {
    if (this.reg && this.live && !this.checked.size) {
      // GET {slug}/export: the whole register with the current search, filters and sort
      const reg = this.reg;
      const sortCol = reg.columns.find((c) => c.key === this.sortKey);
      this.api
        .export(this.slug, {
          ...this.scopeQuery(), format: 'CSV', columns: this.columns.map((c) => c.key).join(','), search: this.search.trim() || undefined,
          sort: sortCol?.key, desc: sortCol ? this.sortDir === -1 : undefined, ...this.filterValues
        })
        .subscribe({
          next: (res) => {
            saveBlob(res, `${this.slug}-${slugify(todayLabel())}.csv`);
            this.notify(`Exported ${this.filtered.length} record${this.filtered.length === 1 ? '' : 's'}`);
          },
          error: async (err) => this.notify(await finBlobError(err, 'The register could not be exported.'))
        });
      return;
    }
    if (this.reg) {
      const onlyChecked = this.checked.size > 0;
      const list = onlyChecked ? this.rows.filter((r) => this.checked.has(this.idOf(r))) : this.filtered;
      this.exportRows(this.config.slug, this.reg, list);
      this.notify(`Exported ${list.length} record${list.length === 1 ? '' : 's'}`);
      return;
    }
    // Overview pages: key figures plus every table on the page
    const rows: CellValue[][] = this.config.kpis.map((k) => [k.label, k.value]);
    for (const w of this.allWidgets()) {
      if (w.type !== 'table') continue;
      rows.push([], [w.title], w.columns.map((c) => (c.group ? `${c.group} ${c.label}` : c.label)), ...w.rows);
      if (w.total) rows.push(w.total);
    }
    downloadCsv(`${this.config.slug}-${slugify(todayLabel())}`, ['Item', 'Value'], rows);
    this.notify('Exported');
  }

  private exportRows(slug: string, reg: Register, list: Row[], keys?: string[]): void {
    const cols = keys ? reg.columns.filter((c) => keys.includes(c.key)) : reg.columns;
    downloadCsv(`${slug}-${slugify(todayLabel())}`, cols.map((c) => c.label), list.map((r) => cols.map((c) => r[c.key] ?? '')));
  }

  importFile(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || !this.reg) return;
    const reg = this.reg;
    file.text().then((text) => {
      const [header, ...data] = parseCsv(text);
      if (!header) {
        this.notify('The file is empty');
        return;
      }
      const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
      const map = header.map((h) => reg.columns.find((c) => norm(c.label) === norm(h) || norm(c.key) === norm(h)) ?? null);
      if (this.live) {
        // POST {slug}/import { rows }: the service adds or updates by key and reports the rows it refused
        const rows = data
          .filter((values) => values.some((v) => v.trim()))
          .map((values) => {
            const row: Record<string, unknown> = {};
            map.forEach((c, i) => {
              if (!c || c.computed) return;
              const v = (values[i] ?? '').trim();
              if (v !== '') row[c.key] = isNumericType(c.type) ? toNumber(v) : v;
            });
            return row;
          });
        if (!rows.length) {
          this.notify('The file has no rows');
          return;
        }
        this.api.importRows(this.slug, rows).subscribe({
          next: (r) => {
            const errs = r.errors ?? [];
            const first = errs[0] ? ` Row ${errs[0].row}${errs[0].key ? ` (${errs[0].key})` : ''}: ${errs[0].messages.join(' ')}` : '';
            this.notify(`Imported: ${r.added} added, ${r.updated} updated, ${r.unchanged} unchanged${errs.length ? `, ${errs.length} refused.${first}` : ''}`);
            this.fetchScreen();
          },
          error: (err) => this.notify(finApiError(err, 'The file could not be imported.'))
        });
        return;
      }
      if (!map.some((c) => c?.key === reg.idKey)) {
        this.notify(`Import needs a "${reg.columns.find((c) => c.key === reg.idKey)?.label}" column`);
        return;
      }
      let added = 0;
      let updated = 0;
      const rows = [...this.rows];
      for (const values of data) {
        let row: Row = reg.defaults?.() ?? {};
        map.forEach((c, i) => {
          if (!c) return;
          const v = values[i] ?? '';
          row[c.key] = isNumericType(c.type) ? (v.trim() === '' ? null : toNumber(v)) : v.trim();
        });
        if (reg.compute) row = reg.compute(row);
        const id = this.idOf(row);
        if (!id) continue;
        const at = rows.findIndex((r) => this.idOf(r) === id);
        if (at >= 0) {
          rows[at] = { ...rows[at], ...row };
          updated++;
        } else {
          rows.push(row);
          added++;
        }
      }
      this.rows = rows;
      this.save();
      this.notify(`Imported: ${added} added, ${updated} updated`);
    });
  }

  // ===== Tabs and grouped views =====

  setTab(i: number): void {
    this.tab = i;
    this.menuId = null;
    this.refresh();
  }

  /** Money / number columns summed in grouped views */
  get sumColumns(): Column[] {
    return (this.reg?.columns ?? []).filter((c) => c.type === 'money' || c.type === 'gainloss').slice(0, 4);
  }

  groupLabel(by: string): string {
    return this.reg?.columns.find((c) => c.key === by)?.label ?? by;
  }

  groups(by: string): GroupRow[] {
    const server = this.liveGroups(by);
    // The service totals its money columns; a summed column it doesn't total is grouped here
    if (server && this.sumColumns.every((c) => c.key in (server.totals ?? {}))) {
      const first = this.sumColumns[0];
      const grand = first ? (server.totals?.[first.key] ?? 0) : server.records;
      return server.groups.map((g) => {
        const sums = this.sumColumns.map((c) => g.totals?.[c.key] ?? 0);
        const base = first ? sums[0] : g.records;
        return { name: g.name, count: g.records, sums, share: grand ? (base / grand) * 100 : 0 };
      });
    }
    const map = new Map<string, Row[]>();
    for (const r of this.filtered) {
      const k = String(r[by] ?? '-') || '-';
      map.set(k, [...(map.get(k) ?? []), r]);
    }
    const first = this.sumColumns[0];
    const grand = first ? sumBy(this.filtered, (r) => toNumber(r[first.key])) : this.filtered.length;
    return [...map.entries()]
      .map(([name, list]) => {
        const sums = this.sumColumns.map((c) => sumBy(list, (r) => toNumber(r[c.key])));
        const base = first ? sums[0] : list.length;
        return { name, count: list.length, sums, share: grand ? (base / grand) * 100 : 0 };
      })
      .sort((a, b) => (b.sums[0] ?? b.count) - (a.sums[0] ?? a.count));
  }

  /**
   * Api builds: GET {slug}/groups?by= with the header scope, search and filters (read once per grouping, again after the screen is re-read).
   * Until it answers, and for a column the service can't group by, the rows on screen are grouped here.
   */
  private liveGroups(by: string): ApiGroups | null {
    if (!this.live || !this.reg) return null;
    const key = `${by}|${this.search.trim()}|${JSON.stringify(this.filterValues)}`;
    const hit = this.groupCache.get(key);
    if (hit === 'loading') return null;
    if (hit) return hit;
    this.groupCache.set(key, 'loading');
    this.api.groups(this.slug, by, { ...this.scopeQuery(), search: this.search.trim() || undefined, ...this.filterValues }).subscribe({
      next: (g) => this.groupCache.set(key, g),
      error: () => {
        /* stays 'loading': the rows on screen are grouped here */
      }
    });
    return null;
  }

  /** Records in a grouped view: the service's count once it has answered */
  groupRecords(by: string): number {
    const server = this.liveGroups(by);
    return server && this.sumColumns.every((c) => c.key in (server.totals ?? {})) ? server.records : this.filtered.length;
  }

  groupTotals(by: string): number[] {
    return this.sumColumns.map((_, i) => sumBy(this.groups(by), (g) => g.sums[i]));
  }

  groupSlices(by: string): ChartSlice[] {
    return this.groups(by).map((g, i) => ({ name: g.name, value: g.sums[0] ?? g.count, color: RA_SERIES_COLORS[i % RA_SERIES_COLORS.length] }));
  }

  groupSeries(by: string): ChartSeries[] {
    const gs = this.groups(by);
    return this.sumColumns.slice(0, 2).map((c, i) => ({ name: c.label, values: gs.map((g) => g.sums[i]), color: RA_SERIES_COLORS[i], type: 'bar' as const }));
  }

  groupLabels(by: string): string[] {
    return this.groups(by).map((g) => g.name);
  }

  exportGroup(by: string): void {
    if (this.live) {
      // A grouped report run: POST reports/runs { groupBy }, then its file
      this.generate({ name: `${this.config.title} by ${this.groupLabel(by)}`, slug: this.slug, groupBy: by }, 'Exported');
      return;
    }
    const gs = this.groups(by);
    downloadCsv(
      `${this.config.slug}-by-${slugify(this.groupLabel(by))}`,
      [this.groupLabel(by), 'Records', ...this.sumColumns.map((c) => c.label), '% of Total'],
      gs.map((g) => [g.name, g.count, ...g.sums, g.share.toFixed(1)])
    );
    this.notify('Exported');
  }

  /** Exports offered on a register page's Reports tab */
  get registerReports(): { title: string; desc: string; run: () => void }[] {
    if (!this.reg) return [];
    const reg = this.reg;
    // Api builds: report runs on the service (POST reports/runs) — the register as filtered here (keys), or grouped (groupBy)
    const registerRun = this.live
      ? () => this.generate({ name: `${this.config.title} Register`, slug: this.slug, keys: this.filtered.map((r) => this.keyOf(r)) }, `${this.config.title} Register generated`)
      : () => this.exportRows(this.config.slug, reg, this.filtered);
    return [
      { title: `${this.config.title} Register`, desc: 'Every record with the current search and filters.', run: registerRun },
      ...reg.filters.map((f) => ({ title: `${this.config.title} by ${f.label}`, desc: `Records and totals grouped by ${f.label.toLowerCase()}.`, run: () => this.exportGroup(f.key) }))
    ];
  }

  runRegisterReport(r: { title: string; run: () => void }): void {
    r.run();
    // Api builds: the run is stored by the service (and added to the history by generate)
    if (this.live) return;
    this.store.reportHistory.unshift({ name: r.title, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: this.config.slug });
  }

  // ===== Financial reports =====

  runReport(item: { title: string; slug?: string }): void {
    if (this.live) {
      // POST reports/runs with the standard report's name and screen; the file is downloaded once generated
      this.generate({ name: item.title, slug: item.slug ?? this.slug }, `${item.title} generated`);
      return;
    }
    const run: ReportRun = { name: item.title, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: item.slug };
    this.store.reportHistory.unshift(run);
    this.downloadRun(run);
    this.notify(`${item.title} generated`);
  }

  downloadRun(run: ReportRun): void {
    if (this.live) {
      // GET reports/runs/{id}/file: the file as it was generated
      if (!run.id) return;
      this.api.reportFile(run.id).subscribe({
        next: (res) => saveBlob(res, `${slugify(run.name)}.${run.format.toLowerCase()}`),
        error: async (err) => this.notify(await finBlobError(err, 'The report file could not be downloaded.'))
      });
      return;
    }
    const cfg = run.slug ? this.pageOf(run.slug) ?? null : null;
    if (cfg?.register) {
      this.exportRows(run.slug!, cfg.register, this.store.rows(this.storeKey(run.slug!), cfg.register));
    } else if (cfg) {
      downloadCsv(slugify(run.name), ['Item', 'Value'], cfg.kpis.map((k) => [k.label, k.value]));
    } else {
      downloadCsv(slugify(run.name), ['Item', 'Value'], this.config.kpis.map((k) => [k.label, k.value]));
    }
  }

  previewRows(run: ReportRun): { cols: Column[]; rows: Row[] } {
    // Api builds: GET reports/runs/{id}/preview (read by openPreview)
    if (this.live) return (run.id && this.previewCache.get(run.id)) || { cols: [], rows: [] };
    const cfg = run.slug ? this.pageOf(run.slug) ?? null : null;
    if (cfg?.register) return { cols: cfg.register.columns, rows: this.store.rows(this.storeKey(run.slug!), cfg.register).slice(0, 10) };
    const src = cfg ?? this.config;
    return { cols: [{ key: 'label', label: 'Item' }, { key: 'value', label: 'Value' }], rows: src.kpis.map((k) => ({ label: k.label, value: k.value })) };
  }

  openSchedule(): void {
    this.drawer = { kind: 'schedule', values: { name: 'Asset Financial Summary', frequency: 'Monthly', recipients: '', format: 'PDF', start: '' }, error: '' };
  }

  get reportNames(): string[] {
    const fromWidgets = this.allWidgets().flatMap((w) => (w.type === 'reports' ? w.items.map((i) => i.title) : []));
    return fromWidgets.length ? fromWidgets : FINANCIAL_MENU.filter((m) => m.slug !== FIN_SETTINGS_SLUG).map((m) => `${m.label} Report`);
  }

  saveSchedule(): void {
    const d = this.drawer;
    if (!d || d.kind !== 'schedule') return;
    if (!d.values['recipients'].trim() || !d.values['start']) {
      d.error = 'Fill in Recipients and First Run.';
      return;
    }
    if (this.live) {
      // POST reports/schedules: recipients are email addresses ("a@x.com, b@x.com"), the first run yyyy-MM-dd (not in the past)
      const name = d.values['name'];
      const slug =
        this.allWidgets().flatMap((w) => (w.type === 'reports' ? w.items : [])).find((i) => i.title === name)?.slug ??
        FINANCIAL_MENU.find((m) => `${m.label} Report` === name)?.slug;
      this.api
        .addSchedule({
          name, slug, format: d.values['format'], frequency: d.values['frequency'], recipients: [d.values['recipients'].trim()], start: d.values['start'],
          site: this.scopeQuery()['site']
        })
        .subscribe({
          next: (s) => {
            this.liveSchedules = [
              { id: s.id, name: s.name, frequency: s.frequency, recipients: (s.recipients ?? []).join(', '), format: s.format, nextRun: stampOf(s.nextRun) },
              ...this.liveSchedules
            ];
            this.drawer = null;
            this.notify('Report scheduled');
          },
          error: (err) => (d.error = finApiError(err, 'The report could not be scheduled.'))
        });
      return;
    }
    const [y, m, day] = d.values['start'].split('-').map(Number);
    this.store.schedules.unshift({
      name: d.values['name'],
      frequency: d.values['frequency'],
      recipients: d.values['recipients'].trim(),
      format: d.values['format'] as 'PDF' | 'XLSX' | 'CSV',
      nextRun: `${String(day).padStart(2, '0')} ${MONTHS[m - 1]} ${y}`
    });
    this.drawer = null;
    this.notify('Report scheduled');
  }

  removeSchedule(i: number): void {
    if (this.live) {
      // DELETE reports/schedules/{id}
      const s = this.liveSchedules[i];
      if (!s?.id) return;
      this.api.removeSchedule(s.id).subscribe({
        next: () => {
          this.liveSchedules = this.liveSchedules.filter((x) => x !== s);
          this.notify('Schedule removed');
        },
        error: (err) => this.notify(finApiError(err, 'The schedule could not be removed.'))
      });
      return;
    }
    this.store.schedules.splice(i, 1);
    this.notify('Schedule removed');
  }

  // ===== Custom report builder =====

  get builderPages(): { slug: string; title: string }[] {
    return Object.keys(FIN_PAGES).map((slug) => this.pageOf(slug) ?? FIN_PAGES[slug]).filter((p) => p.register).map((p) => ({ slug: p.slug, title: p.title }));
  }

  get builderColumns(): Column[] {
    return this.pageOf(this.builderSlug)?.register?.columns ?? [];
  }

  resetBuilderCols(): void {
    this.builderCols = new Set(this.builderColumns.map((c) => c.key));
  }

  toggleBuilderCol(key: string): void {
    if (this.builderCols.has(key)) this.builderCols.delete(key);
    else this.builderCols.add(key);
  }

  runBuilder(): void {
    const cfg = this.pageOf(this.builderSlug)!;
    if (!cfg?.register || !this.builderCols.size) return;
    if (this.live) {
      // POST reports/runs { slug, columns } (CSV, as the button says)
      this.generate({ name: `Custom: ${cfg.title}`, slug: cfg.slug, columns: [...this.builderCols] }, 'Custom report generated');
      return;
    }
    this.exportRows(cfg.slug, cfg.register, this.store.rows(this.storeKey(cfg.slug), cfg.register), [...this.builderCols]);
    this.store.reportHistory.unshift({ name: `Custom: ${cfg.title}`, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: cfg.slug });
    this.notify('Custom report generated');
  }

  // ===== Widget helpers =====

  barMax(w: Widget, colIndex: number): number {
    if (w.type !== 'table') return 1;
    return Math.max(1, ...w.rows.map((r) => toNumber(r[colIndex])));
  }

  /** Column groups for tables with a two-row header */
  headGroups(cols: TableCol[]): { label: string; span: number }[] {
    const out: { label: string; span: number }[] = [];
    for (const c of cols) {
      const label = c.group ?? '';
      const last = out[out.length - 1];
      if (last && last.label === label && label) last.span++;
      else out.push({ label, span: 1 });
    }
    return out;
  }

  hasGroups(cols: TableCol[]): boolean {
    return cols.some((c) => c.group);
  }

  kvValue(f: KvField): string {
    return formatCell(f.value, f.type);
  }

  rightFormatFor(w: Widget) {
    return w.type === 'combo' && w.rightPercent ? this.pctFormat : compactNumber;
  }

  linkRow(value: CellValue): void {
    const row = this.rows.find((r) => this.idOf(r) === String(value));
    if (row) this.select(row);
  }

  // ===== Misc =====

  closeMenus(): void {
    this.menuId = null;
  }

  notify(text: string): void {
    this.toast = text;
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 2600);
  }

  private nowLabel(): string {
    const d = new Date();
    return `${todayLabel()} ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
  }

  trackWidget(i: number, w: Widget): string {
    return `${i}-${w.type}-${'title' in w ? w.title : ''}`;
  }
}
