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
import { FinStore, ReportRun } from '../fin-store';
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
  | { kind: 'preview'; run: ReportRun };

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
  protected readonly dateScope = inject(DateScopeService);
  protected readonly siteScope = inject(SiteScopeService);
  protected slug = '';
  protected loadedSite = '';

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
  /** Shown in an empty register */
  emptyText = 'No records match the search or filters.';
  protected toastTimer: ReturnType<typeof setTimeout> | null = null;

  // Custom report builder
  builderSlug = '';
  builderCols = new Set<string>();

  constructor() {
    // New header date range: back to page 1, untick rows out of range, and redraw the register and widgets
    effect(() => {
      this.dateScope.value();
      const site = this.siteScope.selected();
      untracked(() => {
        if (!this.config) return;
        // New header site: rebuild the page (KPIs, charts, register) for that site
        this.scopeChanged(site);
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
  }

  protected scopeChanged(site: string): void {
    if (site !== this.loadedSite) this.load();
  }

  onPeriod(period: string): void {
    this.notify('Showing ' + (this.config.period?.prefix ?? '') + period);
  }

  /** The page for the site chosen in the header (rebuilt from the sample ledger), with its register rows */
  protected load(): void {
    const site = this.siteScope.selected();
    this.loadedSite = site;
    this.config = finPage(this.slug, site) ?? FIN_PAGES[this.slug];
    this.reg = this.config.register ?? null;
    this.rows = [];
    this.selectedId = null;
    this.checked = new Set();
    if (this.reg) {
      this.rows = this.store.rows(this.storeKey(this.slug), this.reg);
      this.selectedId = this.rows.length ? this.idOf(this.rows[0]) : null;
    }
  }

  /** Register rows are kept per page and site */
  private storeKey(slug: string): string {
    return `${slug}|${this.siteScope.selected()}`;
  }

  protected pageOf(slug: string): FinPageConfig | undefined {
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
    return this.dateScope.filter(this.store.reportHistory, (r) => r.generatedOn);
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

  protected layoutForTab(): LayoutRow[] {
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
  protected allWidgets(): Widget[] {
    return this.resolve(this.config.layout).flatMap((r) => r.cells.flat()).flatMap((w) => (w.type === 'pair' ? w.items : [w]));
  }

  protected resolve(rows: LayoutRow[]): ResolvedRow[] {
    const row = this.selected;
    return rows.map((r) => ({
      cols: r.cols,
      cells: r.cells.map((cell) => cell.map((w: WidgetDef) => (typeof w === 'function' ? w(row, this.scopedRows) : w)).filter((w): w is Widget => !!w))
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
    this.rows = this.rows.filter((r) => this.idOf(r) !== id);
    this.checked.delete(id);
    this.confirmId = null;
    this.save();
    this.notify(`${id} deleted`);
  }

  deleteChecked(): void {
    const n = this.checked.size;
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

  protected toInput(col: Column, value: CellValue): string {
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

  protected fromInput(col: Column, value: string): CellValue {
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
    const missing = this.formColumns.filter((c) => (c.required || c.key === reg.idKey) && !String(d.values[c.key] ?? '').trim());
    if (missing.length) {
      d.error = `Fill in ${missing.map((c) => c.label).join(', ')}.`;
      return;
    }
    let row: Row = { ...(d.original ?? {}) };
    for (const c of this.formColumns) row[c.key] = this.fromInput(c, d.values[c.key] ?? '');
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

  protected exportRows(slug: string, reg: Register, list: Row[], keys?: string[]): void {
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
    return [
      { title: `${this.config.title} Register`, desc: 'Every record with the current search and filters.', run: () => this.exportRows(this.config.slug, reg, this.filtered) },
      ...reg.filters.map((f) => ({ title: `${this.config.title} by ${f.label}`, desc: `Records and totals grouped by ${f.label.toLowerCase()}.`, run: () => this.exportGroup(f.key) }))
    ];
  }

  runRegisterReport(r: { title: string; run: () => void }): void {
    r.run();
    this.notify(`${r.title} exported`);
    this.store.reportHistory.unshift({ name: r.title, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: this.config.slug });
  }

  // ===== Financial reports =====

  runReport(item: { title: string; slug?: string }): void {
    const run: ReportRun = { name: item.title, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: item.slug };
    this.store.reportHistory.unshift(run);
    this.downloadRun(run);
    this.notify(`${item.title} generated`);
  }

  downloadRun(run: ReportRun): void {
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
    return fromWidgets.length ? fromWidgets : FINANCIAL_MENU.map((m) => `${m.label} Report`);
  }

  saveSchedule(): void {
    const d = this.drawer;
    if (!d || d.kind !== 'schedule') return;
    if (!d.values['recipients'].trim() || !d.values['start']) {
      d.error = 'Fill in Recipients and First Run.';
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
    this.exportRows(cfg.slug, cfg.register, this.store.rows(this.storeKey(cfg.slug), cfg.register), [...this.builderCols]);
    this.store.reportHistory.unshift({ name: `Custom: ${cfg.title}`, period: this.period || 'All', generatedOn: this.nowLabel(), generatedBy: 'You', format: 'CSV', slug: cfg.slug });
    this.notify('Custom report generated');
  }

  openDocument(doc: { title: string; url?: string }): void {
    this.notify(`${doc.title} downloaded`);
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
