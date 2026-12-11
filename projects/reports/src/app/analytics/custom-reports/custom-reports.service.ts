import { Injectable, inject } from '@angular/core';
import { SiteScopeService } from 'shared-ui';
import { Observable, delay, from, of, switchMap, throwError } from 'rxjs';
import { DATA_SOURCES, FIELD_GROUPS, RA_MODULES, SCHEDULES, VISIBILITIES, blankDefinition } from './custom-reports.data';
import {
  ASSET_ROWS, DEMO_MODULES, DEMO_USER, FIELD_GROUP_SPECS, FieldGroupSpec, SOURCE_SPECS, SourceSpec, istStamp, seedReports
} from './custom-reports.demo-data';
import { COUNT_KEY, fieldOf, groupsOf, isNumeric, outputColumns, runReport, sourceOf } from './custom-reports.engine';
import {
  Aggregate, CalcOperator, CustomReport, DataSource, FieldDef, FieldGroup, FieldKind, FilterOperator, PreviewResult,
  ReportDefinition, ReportRow, ReportVisibility, VizType
} from './custom-reports.model';

// Custom reports for the static demo (no backend). Reports live in memory (seeded from custom-reports.demo-data.ts) and run in
// the browser against the demo asset rows. The service keeps the shape of the Report Analytics API client it replaces
// (/api/custom-reports): library filters, summary, owners, CRUD, publish / unpublish, duplicate, favourites, preview,
// export and template import. Errors are emitted as { status, error } like HttpErrorResponse, so apiError() reads them.

/** Current date-time in Asia/Kolkata (UTC+5:30) as 'YYYY-MM-DDTHH:mm'. */
export function istNow(): string {
  return istStamp();
}

export function cloneReport(r: CustomReport): CustomReport {
  return JSON.parse(JSON.stringify(r)) as CustomReport;
}

/** The API's row limit for a report without one. */
const DEFAULT_ROW_LIMIT = 1000;
const PREVIEW_LIMIT = 50;
/** Simulated round trip, so loading states behave as with the API */
const LATENCY = 120;
const NOT_SCHEDULED = SCHEDULES[0];
const TEMPLATE_FORMAT = 'asset360.custom-reports';

// ----- API definition shape (what a report template carries; also the preview signature) -----

interface ApiCalculatedField { key: string; label: string; leftOperand: string; operator: string; rightOperand: string | null; dataType: string; decimals: number }
interface ApiFilter { field: string; operator: string; value: string | null; values?: string[]; valueTo?: string | null }
interface ApiAggregation { field: string | null; function: string; label?: string | null }
interface ApiSort { field: string; direction: string }
interface ApiVisualization {
  chartType: string; title?: string | null; xAxisField?: string | null; yAxisField?: string | null; defaultView?: string;
  showDataLabels?: boolean; maxCategories?: number;
}
export interface ApiDefinition {
  dataSources: string[];
  selectedFields: string[];
  calculatedFields: ApiCalculatedField[];
  filters: ApiFilter[];
  filterLogic: string;
  groupBy: string[];
  aggregations: ApiAggregation[];
  sorts: ApiSort[];
  rowLimit: number;
  visualization: ApiVisualization;
}

export interface CustomReportOwner {
  id: string;
  name: string;
}

/** Library query (the API's GET /api/custom-reports parameters). */
export interface LibraryQuery {
  search?: string;
  owner?: string;
  module?: string;
  status?: string;
  sortBy?: 'updatedAt' | 'reportName';
  sortDirection?: 'asc' | 'desc';
}

export interface ImportResult {
  created: number;
  failed: { reportName: string | null; message: string }[];
}

/** One report in an exported template file. */
interface ReportTemplate {
  reportName?: unknown;
  description?: unknown;
  module?: unknown;
  visibility?: unknown;
  schedule?: unknown;
  definition?: unknown;
}

/** Error in the shape of an HttpErrorResponse (status + ProblemDetails body). */
interface DemoError {
  status: number;
  error: { title: string; errors?: Record<string, string[]> } | null;
}

const CALC_TO_API: Record<CalcOperator, string> = { '+': '+', '-': '-', '×': '*', '÷': '/' };
const CALC_FROM_API: Record<string, CalcOperator> = { '+': '+', '-': '-', '*': '×', '/': '÷', '×': '×', '÷': '÷' };
const FILTER_TO_API: Record<FilterOperator, string> = {
  equals: 'equals', 'not equals': 'notEquals', contains: 'contains',
  '=': 'equals', '≠': 'notEquals', '>': 'greaterThan', '<': 'lessThan', '≥': 'greaterOrEqual', '≤': 'lessOrEqual',
  on: 'equals', before: 'lessThan', after: 'greaterThan'
};
const AGG_TO_API: Record<Aggregate, string> = { Sum: 'sum', Average: 'avg', Min: 'min', Max: 'max' };
const AGG_FROM_API: Record<string, Aggregate> = { sum: 'Sum', avg: 'Average', min: 'Min', max: 'Max' };
const VIZ_FROM_API: Record<string, VizType> = { Table: 'Table', Bar: 'Bar', 'Horizontal bar': 'Bar', Line: 'Line', Area: 'Line', Pie: 'Donut', Donut: 'Donut' };

function fail<T>(status: number, title: string, field?: string): Observable<T> {
  const error: DemoError = { status, error: { title, ...(field ? { errors: { [field]: [title] } } : {}) } };
  return throwError(() => error);
}

function reply<T>(value: T): Observable<T> {
  return of(value).pipe(delay(LATENCY));
}

@Injectable({ providedIn: 'root' })
export class CustomReportsService {
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Demo rows at the header's site (rows without a location are kept). */
  private get siteRows(): ReportRow[] {
    return ASSET_ROWS.filter((r) => !r['location'] || this.siteScope.matches(String(r['location'])));
  }

  /** Every saved report (the in-memory store, full definitions) */
  private store: CustomReport[] = seedReports();
  private nextId = Math.max(1000, ...this.store.map((r) => Number(r.id.replace(/\D/g, '')) || 0)) + 1;

  private items: CustomReport[] = [];
  private summary = { total: 0, published: 0, scheduled: 0, drafts: 0 };
  private catalogLoaded = false;

  /** The library (current filters). */
  get reports(): CustomReport[] {
    return this.items;
  }

  /** Tiles: total / published / scheduled / drafts. */
  get stats(): { total: number; published: number; scheduled: number; drafts: number } {
    return this.summary;
  }

  get(id: string): CustomReport | undefined {
    return this.items.find((r) => r.id === id);
  }

  isNameTaken(name: string, exceptId = ''): boolean {
    const n = name.trim().toLowerCase();
    return this.store.some((r) => r.id !== exceptId && r.name.trim().toLowerCase() === n);
  }

  blank(): CustomReport {
    return {
      // New reports start with every dropdown empty: the user picks the source, aggregate, row limit, visibility and schedule
      ...blankDefinition(''),
      aggregate: '' as Aggregate,
      rowLimit: null,
      id: '',
      name: '',
      description: '',
      owner: DEMO_USER.name,
      ownerId: DEMO_USER.id,
      canEdit: true,
      loaded: true,
      module: 'Assets',
      status: 'Draft',
      favourite: false,
      updatedAt: istNow(),
      visibility: '' as ReportVisibility,
      schedule: ''
    };
  }

  // ----- Catalogue -----

  /** Fills DATA_SOURCES, FIELD_GROUPS and RA_MODULES in place (once). */
  loadCatalog(): Observable<void> {
    if (!this.catalogLoaded) {
      RA_MODULES.splice(0, RA_MODULES.length, ...DEMO_MODULES);
      FIELD_GROUPS.splice(0, FIELD_GROUPS.length, ...buildGroups(FIELD_GROUP_SPECS));
      DATA_SOURCES.splice(0, DATA_SOURCES.length, ...buildSources(SOURCE_SPECS, DEMO_MODULES));
      this.catalogLoaded = true;
    }
    return of(undefined);
  }

  // ----- Library -----

  /** The reports visible to the current user matching the filters and sort. Library items carry no definition (loaded = false). */
  loadLibrary(query: LibraryQuery): Observable<CustomReport[]> {
    const search = (query.search ?? '').trim().toLowerCase();
    let list = this.visible().filter(
      (r) =>
        (!search || r.name.toLowerCase().includes(search) || r.description.toLowerCase().includes(search)) &&
        (!query.owner || r.ownerId === query.owner) &&
        (!query.module || r.module === query.module) &&
        (!query.status || r.status === query.status)
    );
    const dir = query.sortDirection === 'asc' ? 1 : query.sortDirection === 'desc' ? -1 : query.sortBy === 'reportName' ? 1 : -1;
    list = [...list].sort((a, b) =>
      (query.sortBy === 'reportName' ? a.name.localeCompare(b.name) : a.updatedAt.localeCompare(b.updatedAt)) * dir
    );
    this.items = list.map((r) => this.listItem(r));
    return reply(this.items);
  }

  /** Summary tiles over the reports the current user can see. */
  loadSummary(): Observable<void> {
    const all = this.visible();
    this.summary = {
      total: all.length,
      published: all.filter((r) => r.status === 'Published').length,
      scheduled: all.filter((r) => r.status === 'Scheduled').length,
      drafts: all.filter((r) => r.status === 'Draft').length
    };
    return reply(undefined);
  }

  /** The Owner filter: everyone who owns a visible report. */
  owners(): Observable<CustomReportOwner[]> {
    const seen = new Map<string, string>();
    for (const r of this.visible()) if (r.ownerId && !seen.has(r.ownerId)) seen.set(r.ownerId, r.owner || r.ownerId);
    const list = [...seen.entries()].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
    return reply(list);
  }

  // ----- Report CRUD and actions -----

  /** The full report (definition included) for the builder. */
  load(id: string): Observable<CustomReport> {
    const r = this.find(id);
    return r ? reply(this.full(r)) : fail<CustomReport>(404, 'The report no longer exists.');
  }

  /** Creates (new id) or updates the report; emits the stored copy. */
  save(report: CustomReport, step = 1): Observable<CustomReport> {
    void step;
    const existing = report.id ? this.find(report.id) : undefined;
    if (report.id && !existing) return fail(404, 'The report no longer exists.');
    if (existing && existing.ownerId !== DEMO_USER.id) return fail(403, 'Only the report owner can change this report.');
    const name = report.name.trim();
    if (name.length < 3) return fail(400, name ? 'Use at least 3 characters for the report name.' : 'Report name is required.', 'reportName');
    if (this.isNameTaken(name, report.id)) return fail(409, 'Another custom report already uses this name.', 'reportName');
    if (!report.sourceKey || !DATA_SOURCES.some((s) => s.key === report.sourceKey)) return fail(400, 'Select a data source.', 'dataSources');
    const unknown = report.fields.find((k) => !fieldOf(report, k));
    if (unknown) return fail(400, `Unknown field “${unknown}”.`, 'selectedFields');

    const schedule = SCHEDULES.includes(report.schedule) ? report.schedule : NOT_SCHEDULED;
    let status = existing?.status ?? 'Draft';
    // A live report follows its schedule: Scheduled with one, Published without
    if (status !== 'Draft') status = schedule !== NOT_SCHEDULED ? 'Scheduled' : 'Published';
    const stored: CustomReport = {
      ...cloneReport(report),
      aggregate: report.aggregate || 'Sum',
      id: existing?.id ?? this.newId(),
      name,
      description: report.description.trim(),
      owner: existing?.owner ?? DEMO_USER.name,
      ownerId: existing?.ownerId ?? DEMO_USER.id,
      module: sourceOf(report.sourceKey).module,
      status,
      favourite: existing?.favourite ?? false,
      updatedAt: istNow(),
      visibility: VISIBILITIES.includes(report.visibility) ? report.visibility : 'My team',
      schedule,
      canEdit: true,
      loaded: true
    };
    this.put(stored);
    return reply(this.full(stored));
  }

  remove(id: string): Observable<void> {
    const r = this.find(id);
    if (!r) return fail(404, 'The report no longer exists.');
    if (r.ownerId !== DEMO_USER.id) return fail(403, 'Only the report owner can change this report.');
    this.store = this.store.filter((x) => x.id !== id);
    this.items = this.items.filter((x) => x.id !== id);
    return reply(undefined);
  }

  /** Published, or Scheduled when the report has a schedule (the report must be complete). */
  publish(id: string): Observable<CustomReport> {
    const r = this.find(id);
    if (!r) return fail(404, 'The report no longer exists.');
    if (r.ownerId !== DEMO_USER.id) return fail(403, 'Only the report owner can change this report.');
    if (!r.fields.length) return fail(400, 'Select at least one field before publishing.', 'selectedFields');
    r.status = r.schedule && r.schedule !== NOT_SCHEDULED ? 'Scheduled' : 'Published';
    r.updatedAt = istNow();
    this.syncItem(r);
    return reply(this.full(r));
  }

  /** Back to Draft (a schedule is kept but stops running). */
  unpublish(id: string): Observable<CustomReport> {
    const r = this.find(id);
    if (!r) return fail(404, 'The report no longer exists.');
    if (r.ownerId !== DEMO_USER.id) return fail(403, 'Only the report owner can change this report.');
    r.status = 'Draft';
    r.updatedAt = istNow();
    this.syncItem(r);
    return reply(this.full(r));
  }

  /** A Draft copy owned by the current user, with a unique name. */
  duplicate(id: string): Observable<CustomReport> {
    const source = this.find(id);
    if (!source) return fail(404, 'The report no longer exists.');
    const copy: CustomReport = {
      ...cloneReport(source),
      id: this.newId(),
      name: this.uniqueName(`${source.name} (Copy)`),
      owner: DEMO_USER.name,
      ownerId: DEMO_USER.id,
      status: 'Draft',
      favourite: false,
      updatedAt: istNow(),
      canEdit: true,
      loaded: true
    };
    this.store = [copy, ...this.store];
    this.items = [this.listItem(copy), ...this.items];
    return reply(this.full(copy));
  }

  /** Favourites are per user: any visible report can be starred. */
  setFavourite(id: string, favourite: boolean): Observable<void> {
    const r = this.find(id);
    if (!r) return fail(404, 'The report no longer exists.');
    r.favourite = favourite;
    const item = this.get(id);
    if (item) item.favourite = favourite;
    return reply(undefined);
  }

  // ----- Preview, export, import -----

  /** Runs the definition (or the saved report when its definition is unchanged) against the demo rows. */
  preview(def: ReportDefinition, savedId: string | null, limit = PREVIEW_LIMIT): Observable<PreviewResult> {
    let source: ReportDefinition = def;
    if (savedId) {
      const saved = this.find(savedId);
      if (!saved) return fail(404, 'The report no longer exists.');
      source = saved;
    }
    if (!source.sourceKey || !groupsOf(source.sourceKey).length) return fail(400, 'Select a data source.', 'dataSources');
    if (!outputColumns(source).length) return fail(400, 'Select at least one field.', 'selectedFields');
    const run = runReport(source, this.siteRows, DEFAULT_ROW_LIMIT);
    const result: PreviewResult = {
      columns: run.columns,
      rows: run.rows.slice(0, Math.max(0, limit)),
      matched: run.matched,
      labelKey: run.labelKey,
      valueKey: run.valueKey,
      title: run.title,
      points: run.chart ? run.rows.map((r) => ({ label: String(r[run.labelKey] ?? ''), value: Number(r[run.valueKey]) || 0 })) : null
    };
    return reply(result);
  }

  /** The report's data (every row up to its row limit) as an Excel workbook or CSV file. */
  exportData(id: string, format: 'xlsx' | 'csv'): Observable<Blob> {
    // xlsx (~600 KB) is loaded on first Excel export, not with the page (CSV needs no library)
    if (format === 'csv') return this.exportDataWith(undefined as never, id, format);
    return from(import('xlsx')).pipe(switchMap((XLSX) => this.exportDataWith(XLSX, id, format)));
  }

  private exportDataWith(XLSX: typeof import('xlsx'), id: string, format: 'xlsx' | 'csv'): Observable<Blob> {
    const r = this.find(id);
    if (!r) return fail(404, 'The report no longer exists.');
    if (!r.sourceKey || !outputColumns(r).length) return fail(400, 'Select at least one field before exporting the report.', 'selectedFields');
    const run = runReport(r, this.siteRows, DEFAULT_ROW_LIMIT);
    const table: (string | number)[][] = [run.columns.map((c) => c.label), ...run.rows.map((row) => run.columns.map((c) => row[c.key] ?? ''))];
    if (format === 'csv') {
      const csv = table.map((line) => line.map(csvCell).join(',')).join('\r\n');
      return reply(new Blob(['﻿' + csv], { type: 'text/csv;charset=utf-8' }));
    }
    const sheet = XLSX.utils.aoa_to_sheet(table);
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, sheet, sheetName(r.name));
    const data = XLSX.write(book, { bookType: 'xlsx', type: 'array' }) as ArrayBuffer;
    return reply(new Blob([data], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' }));
  }

  /** The listed reports as importable templates (JSON). */
  exportTemplates(ids: string[]): Observable<Blob> {
    const reports = ids.map((id) => this.find(id)).filter((r): r is CustomReport => !!r);
    const file = {
      format: TEMPLATE_FORMAT,
      version: 1,
      exportedAt: new Date().toISOString(),
      reports: reports.map((r) => ({
        reportName: r.name,
        description: r.description,
        module: r.module,
        visibility: r.visibility,
        schedule: r.schedule,
        definition: toApiDefinition(r)
      }))
    };
    return reply(new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' }));
  }

  /** Reads a template file: each valid template becomes a Draft owned by the current user. */
  importFile(file: File): Observable<ImportResult> {
    return new Observable<ImportResult>((subscriber) => {
      let cancelled = false;
      file
        .text()
        .then((text) => {
          if (cancelled) return;
          let parsed: unknown;
          try {
            parsed = JSON.parse(text);
          } catch {
            subscriber.error({ status: 400, error: { title: 'The file is not valid JSON.' } } as DemoError);
            return;
          }
          const templates = templatesOf(parsed);
          if (!templates) {
            subscriber.error({ status: 400, error: { title: 'The file does not contain custom report templates.' } } as DemoError);
            return;
          }
          const result: ImportResult = { created: 0, failed: [] };
          for (const t of templates) {
            const outcome = this.importTemplate(t);
            if (typeof outcome === 'string') {
              result.failed.push({ reportName: typeof t?.reportName === 'string' ? t.reportName : null, message: outcome });
            } else {
              result.created++;
            }
          }
          setTimeout(() => {
            if (cancelled) return;
            subscriber.next(result);
            subscriber.complete();
          }, LATENCY);
        })
        .catch(() => {
          if (!cancelled) subscriber.error({ status: 400, error: { title: 'The file could not be read.' } } as DemoError);
        });
      return () => (cancelled = true);
    });
  }

  // ----- Store helpers -----

  private find(id: string): CustomReport | undefined {
    return this.store.find((r) => r.id === id && this.canSee(r));
  }

  private canSee(r: CustomReport): boolean {
    return r.ownerId === DEMO_USER.id || r.visibility !== 'Only me';
  }

  private visible(): CustomReport[] {
    return this.store.filter((r) => this.canSee(r));
  }

  private newId(): string {
    return `CR-${this.nextId++}`;
  }

  /** "Name", "Name 2", "Name 3"… until free. */
  private uniqueName(name: string): string {
    if (!this.isNameTaken(name)) return name;
    let i = 2;
    while (this.isNameTaken(`${name} ${i}`)) i++;
    return `${name} ${i}`;
  }

  /** Full copy for the builder (canEdit from the owner). */
  private full(r: CustomReport): CustomReport {
    return { ...cloneReport(r), canEdit: r.ownerId === DEMO_USER.id, loaded: true };
  }

  /** Library list item: like the API list, it has no definition (open the report to load it). */
  private listItem(r: CustomReport): CustomReport {
    return { ...this.full(r), ...blankDefinition(''), viz: r.viz, loaded: false };
  }

  private put(stored: CustomReport): void {
    const i = this.store.findIndex((r) => r.id === stored.id);
    this.store = i < 0 ? [stored, ...this.store] : this.store.map((r) => (r.id === stored.id ? stored : r));
    this.syncItem(stored);
  }

  private syncItem(r: CustomReport): void {
    const item = this.listItem(r);
    const i = this.items.findIndex((x) => x.id === r.id);
    this.items = i < 0 ? [item, ...this.items] : this.items.map((x) => (x.id === r.id ? item : x));
  }

  /** Validates one template and stores it as a Draft; returns the problem when it cannot be imported. */
  private importTemplate(t: ReportTemplate): CustomReport | string {
    if (!t || typeof t !== 'object') return 'Invalid template.';
    const name = typeof t.reportName === 'string' ? t.reportName.trim() : '';
    if (name.length < 3) return 'Report name is required (at least 3 characters).';
    const def = definitionOf(t.definition);
    if (!def) return 'The template has no report definition.';
    if (!DATA_SOURCES.some((s) => s.key === def.sourceKey)) return 'The template uses an unknown data source.';
    const baseKeys = new Set(groupsOf(def.sourceKey).flatMap((g) => g.fields).map((f) => f.key));
    const badCalc = def.calcFields.find((c) => !c.key || !c.label || !baseKeys.has(c.left) || !baseKeys.has(c.right));
    if (badCalc) return `Calculated field “${badCalc.label || badCalc.key}” uses unknown fields.`;
    const keys = new Set([...baseKeys, ...def.calcFields.map((c) => c.key)]);
    if (!def.fields.length) return 'Select at least one field.';
    const badField = [...def.fields, ...def.filters.map((f) => f.field)].find((k) => !keys.has(k));
    if (badField) return `Unknown field “${badField}”.`;
    if (def.groupBy && !keys.has(def.groupBy)) return `Unknown group-by field “${def.groupBy}”.`;
    if (def.sortBy && def.sortBy !== COUNT_KEY && !keys.has(def.sortBy)) def.sortBy = '';
    if (def.chartValue && def.chartValue !== COUNT_KEY && !keys.has(def.chartValue)) def.chartValue = '';
    if (def.rowLimit !== null && (!Number.isFinite(def.rowLimit) || def.rowLimit < 1)) def.rowLimit = null;

    const visibility = visibilityFrom(t.visibility);
    const schedule = typeof t.schedule === 'string' && SCHEDULES.includes(t.schedule) ? t.schedule : NOT_SCHEDULED;
    const report: CustomReport = {
      ...def,
      id: this.newId(),
      name: this.uniqueName(name),
      description: typeof t.description === 'string' ? t.description.trim() : '',
      owner: DEMO_USER.name,
      ownerId: DEMO_USER.id,
      module: sourceOf(def.sourceKey).module,
      status: 'Draft',
      favourite: false,
      updatedAt: istNow(),
      visibility,
      schedule,
      canEdit: true,
      loaded: true
    };
    this.store = [report, ...this.store];
    return report;
  }
}

// ----- Catalogue builders (as the API client built them from /data-sources and /fields) -----

function groupKey(source: string, group: string): string {
  return `${source}|${group}`;
}

/** One UI group per field group and data source, so combining sources shows exactly their fields. */
function buildGroups(groups: FieldGroupSpec[]): FieldGroup[] {
  const out: FieldGroup[] = [];
  for (const g of groups) {
    const bySource = new Map<string, FieldDef[]>();
    for (const f of g.fields) {
      const key = groupKey(f.dataSource, g.group);
      const field: FieldDef = { key: f.key, label: f.label, kind: f.kind, group: key, ...(f.values ? { values: [...f.values] } : {}) };
      bySource.set(key, [...(bySource.get(key) ?? []), field]);
    }
    for (const [key, fields] of bySource) out.push({ key, label: g.group, fields });
  }
  return out;
}

/** Required source alone and with every combination of the optional sources. Reads FIELD_GROUPS (build the groups first). */
function buildSources(sources: SourceSpec[], modules: string[]): DataSource[] {
  const required = sources.filter((s) => s.required);
  const optional = sources.filter((s) => !s.required);
  const out: DataSource[] = [];
  for (let mask = 0; mask < 1 << optional.length; mask++) {
    const extra = optional.filter((_, i) => mask & (1 << i));
    const picked = [...required, ...extra];
    if (!picked.length) continue;
    const keys = picked.map((s) => s.key);
    const moduleName = extra.length === 1 ? modules.find((m) => m.toLowerCase() === extra[0].label.toLowerCase()) : undefined;
    out.push({
      key: keys.join('+'),
      label: picked.map((s) => s.label).join(' + '),
      module: moduleName ?? modules.find((m) => m === 'Assets') ?? modules[0] ?? 'Assets',
      groups: FIELD_GROUPS.filter((g) => keys.includes(g.key.split('|')[0])).map((g) => g.key),
      sources: keys,
      description: picked.map((s) => s.description).join(' · ')
    });
  }
  return out.sort((a, b) => a.sources.length - b.sources.length);
}

// ----- Definition mapping (templates and the preview signature) -----

/** Output column key → API column key (aggregations are named <function>_<field>, the record count is "count"). */
function columnToApi(def: ReportDefinition, key: string): string {
  if (!key) return '';
  if (key === COUNT_KEY) return 'count';
  if (def.groupBy && key !== def.groupBy) return `${AGG_TO_API[def.aggregate || 'Sum']}_${key}`;
  return key;
}

function columnFromApi(key: string | null | undefined): string {
  if (!key) return '';
  if (key === 'count') return COUNT_KEY;
  const m = /^(sum|avg|min|max)_(.+)$/.exec(key);
  return m ? m[2] : key;
}

export function toApiDefinition(def: ReportDefinition): ApiDefinition {
  const source = sourceOf(def.sourceKey);
  const cols = outputColumns(def);
  const group = def.groupBy ? fieldOf(def, def.groupBy) : undefined;
  const numeric = cols.filter((c) => isNumeric(c.kind) && c.key !== COUNT_KEY && c.key !== def.groupBy);
  const labelCol = group ? cols[0] : cols.find((c) => !isNumeric(c.kind));
  const valueCol = cols.find((c) => c.key === def.chartValue && isNumeric(c.kind)) ?? cols.find((c) => isNumeric(c.kind));
  const chart = def.viz !== 'Table' && !!labelCol && !!valueCol;
  return {
    dataSources: def.sourceKey ? def.sourceKey.split('+') : source.sources,
    selectedFields: [...def.fields],
    calculatedFields: def.calcFields.map((c) => ({
      key: c.key, label: c.label, leftOperand: c.left, operator: CALC_TO_API[c.op], rightOperand: c.right, dataType: 'number', decimals: 2
    })),
    filters: def.filters
      .filter((f) => f.field && f.op && f.value.trim())
      .map((f) => ({ field: f.field, operator: FILTER_TO_API[f.op] ?? 'equals', value: f.value.trim() })),
    filterLogic: 'And',
    groupBy: group ? [group.key] : [],
    aggregations: group
      ? [{ field: null, function: 'count' }, ...numeric.map((c) => ({ field: c.key, function: AGG_TO_API[def.aggregate || 'Sum'] }))]
      : [],
    sorts: def.sortBy ? [{ field: columnToApi(def, def.sortBy), direction: def.sortDir }] : [],
    rowLimit: def.rowLimit ?? DEFAULT_ROW_LIMIT,
    visualization: {
      // A chart needs both axes; without them the report stays a table
      chartType: chart ? def.viz : 'Table',
      xAxisField: chart && labelCol ? columnToApi(def, labelCol.key) : null,
      yAxisField: chart && valueCol ? columnToApi(def, valueCol.key) : null,
      defaultView: chart ? 'Chart' : 'Table',
      showDataLabels: true,
      maxCategories: 6
    }
  };
}

function fromApiDefinition(d: ApiDefinition): ReportDefinition {
  const order = DATA_SOURCES.length ? DATA_SOURCES[DATA_SOURCES.length - 1].sources : ['assets', 'maintenance', 'inspection'];
  const sources = [...(d.dataSources ?? [])].sort((a, b) => order.indexOf(a) - order.indexOf(b));
  const calcFields = (d.calculatedFields ?? []).map((c) => ({
    key: c.key, label: c.label, left: c.leftOperand, op: CALC_FROM_API[c.operator] ?? '+', right: c.rightOperand ?? ''
  }));
  const def: ReportDefinition = {
    ...blankDefinition(sources.join('+')),
    fields: [...(d.selectedFields ?? [])],
    calcFields,
    groupBy: d.groupBy?.[0] ?? '',
    aggregate: AGG_FROM_API[(d.aggregations ?? []).find((a) => a.field && AGG_FROM_API[a.function])?.function ?? 'sum'] ?? 'Sum',
    rowLimit: typeof d.rowLimit === 'number' && d.rowLimit < DEFAULT_ROW_LIMIT ? d.rowLimit : null,
    viz: VIZ_FROM_API[d.visualization?.chartType ?? 'Table'] ?? 'Table'
  };
  const sort = d.sorts?.[0];
  def.sortBy = columnFromApi(sort?.field);
  def.sortDir = sort?.direction === 'asc' ? 'asc' : 'desc';
  def.chartValue = columnFromApi(d.visualization?.yAxisField);
  def.filters = (d.filters ?? []).map((f) => {
    const kind = fieldOf(def, f.field)?.kind ?? 'text';
    return { field: f.field, op: filterFromApi(f.operator, kind), value: f.value ?? (f.values ?? []).join(', ') };
  });
  return def;
}

function filterFromApi(op: string, kind: FieldKind): FilterOperator {
  if (kind === 'date') return op === 'lessThan' || op === 'lessOrEqual' ? 'before' : op === 'greaterThan' || op === 'greaterOrEqual' ? 'after' : 'on';
  if (isNumeric(kind)) {
    const numeric: Record<string, FilterOperator> = {
      equals: '=', notEquals: '≠', greaterThan: '>', lessThan: '<', greaterOrEqual: '≥', lessOrEqual: '≤'
    };
    return numeric[op] ?? '=';
  }
  return op === 'notEquals' ? 'not equals' : op === 'contains' ? 'contains' : 'equals';
}

/** A template definition: the API shape (dataSources, selectedFields…) or the UI shape (sourceKey, fields…). */
function definitionOf(raw: unknown): ReportDefinition | null {
  if (!raw || typeof raw !== 'object') return null;
  const d = raw as Record<string, unknown>;
  try {
    if (Array.isArray(d['dataSources']) && Array.isArray(d['selectedFields'])) {
      const api = d as unknown as ApiDefinition;
      if (!api.dataSources.every((s) => typeof s === 'string') || !api.selectedFields.every((s) => typeof s === 'string')) return null;
      return fromApiDefinition(api);
    }
    if (typeof d['sourceKey'] === 'string' && Array.isArray(d['fields'])) {
      const ui = JSON.parse(JSON.stringify(d)) as Partial<ReportDefinition>;
      const def: ReportDefinition = { ...blankDefinition(ui.sourceKey), ...ui } as ReportDefinition;
      def.fields = (def.fields ?? []).filter((k): k is string => typeof k === 'string');
      def.calcFields = Array.isArray(def.calcFields) ? def.calcFields : [];
      def.filters = (Array.isArray(def.filters) ? def.filters : []).map((f) => ({ field: String(f.field ?? ''), op: f.op, value: String(f.value ?? '') }));
      return def;
    }
  } catch {
    return null;
  }
  return null;
}

/** The templates in an import file: { reports: [...] }, a bare array, or a single template. */
function templatesOf(parsed: unknown): ReportTemplate[] | null {
  if (Array.isArray(parsed)) return parsed as ReportTemplate[];
  if (parsed && typeof parsed === 'object') {
    const o = parsed as Record<string, unknown>;
    for (const key of ['reports', 'templates', 'items']) if (Array.isArray(o[key])) return o[key] as ReportTemplate[];
    if ('reportName' in o) return [o as ReportTemplate];
  }
  return null;
}

function visibilityFrom(v: unknown): ReportVisibility {
  if (v === 'Private' || v === 'Only me') return 'Only me';
  if (v === 'Organization') return 'Organization';
  return 'My team';
}

function csvCell(v: string | number): string {
  const s = String(v);
  return /[",\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
}

/** Excel sheet names: at most 31 characters, none of : \ / ? * [ ] */
function sheetName(name: string): string {
  return name.replace(/[:\\/?*[\]]/g, ' ').trim().slice(0, 31) || 'Report';
}

/** Shared by the page for error toasts (errors carry { status, error } like HttpErrorResponse). */
export function apiError(err: { status?: number; error?: unknown }, fallback: string): string {
  if (err?.status === 0) return `${fallback} The Report Analytics service is not reachable.`;
  if (err?.status === 403) return 'Only the report owner can change this report.';
  if (err?.status === 404) return 'The report no longer exists.';
  const body = err?.error as { title?: string; detail?: string; errors?: Record<string, string[]> } | string | null;
  if (typeof body === 'string' && body) return body;
  if (body && typeof body === 'object') {
    const first = body.errors ? Object.values(body.errors).flat()[0] : '';
    return first || body.detail || body.title || fallback;
  }
  return fallback;
}
