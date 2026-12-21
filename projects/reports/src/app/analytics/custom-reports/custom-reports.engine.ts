import { DATA_SOURCES, FIELD_GROUPS } from './custom-reports.data';
import {
  Aggregate, CalcField, CalcOperator, DataSource, FieldDef, FieldGroup, FieldKind, FilterOperator, PreviewColumn,
  ReportDefinition, ReportFilter, ReportRow
} from './custom-reports.model';

// Report definition helpers for the builder, and the in-browser report runner (static demo: no reporting API)

export const COUNT_KEY = '__count';

/** Placeholder until the data sources are loaded */
const NO_SOURCE: DataSource = { key: '', label: 'No data source', module: 'Assets', groups: [], sources: [], description: '' };

export function isNumeric(kind: FieldKind): boolean {
  return kind === 'number' || kind === 'money' || kind === 'percent';
}

export function sourceOf(key: string): DataSource {
  return DATA_SOURCES.find((s) => s.key === key) ?? DATA_SOURCES[0] ?? NO_SOURCE;
}

export function groupsOf(sourceKey: string): FieldGroup[] {
  const source = sourceOf(sourceKey);
  return source.groups.map((k) => FIELD_GROUPS.find((g) => g.key === k)).filter((g): g is FieldGroup => !!g);
}

/** Fields of the data source plus the report's calculated fields. */
export function availableFields(def: ReportDefinition): FieldDef[] {
  const base = groupsOf(def.sourceKey).flatMap((g) => g.fields);
  return [...base, ...def.calcFields.map(calcAsField)];
}

export function calcAsField(c: CalcField): FieldDef {
  return { key: c.key, label: c.label, kind: 'number', group: 'calculated' };
}

export function fieldOf(def: ReportDefinition, key: string): FieldDef | undefined {
  if (key === COUNT_KEY) return { key, label: 'Records', kind: 'number', group: '' };
  const calc = def.calcFields.find((c) => c.key === key);
  return calc ? calcAsField(calc) : FIELD_GROUPS.flatMap((g) => g.fields).find((f) => f.key === key);
}

export function operatorsFor(kind: FieldKind): FilterOperator[] {
  if (isNumeric(kind)) return ['=', '≠', '>', '<', '≥', '≤'];
  if (kind === 'date') return ['on', 'before', 'after'];
  return ['equals', 'not equals', 'contains'];
}

/** Validation message for a filter row, or '' when it is usable. */
export function filterError(def: ReportDefinition, f: ReportFilter): string {
  const field = fieldOf(def, f.field);
  if (!field) return 'Choose a field.';
  if (!f.op) return 'Choose an operator.';
  const value = f.value.trim();
  if (!value) return 'Enter a value.';
  if (isNumeric(field.kind) && Number.isNaN(Number(value))) return 'Enter a number.';
  if (field.kind === 'date' && Number.isNaN(new Date(value).getTime())) return 'Enter a valid date.';
  return '';
}

/** Output columns for the current definition (grouped reports show the group, a record count and numeric fields). */
export function outputColumns(def: ReportDefinition): PreviewColumn[] {
  const selected = def.fields.map((k) => fieldOf(def, k)).filter((f): f is FieldDef => !!f);
  const group = def.groupBy ? fieldOf(def, def.groupBy) : undefined;
  if (!group) return selected.map((f) => ({ key: f.key, label: f.label, kind: f.kind }));
  const numeric = selected.filter((f) => isNumeric(f.kind) && f.key !== group.key);
  return [
    { key: group.key, label: group.label, kind: group.kind },
    { key: COUNT_KEY, label: 'Records', kind: 'number' },
    ...numeric.map((f) => ({ key: f.key, label: `${f.label} (${(def.aggregate || 'Sum').toLowerCase()})`, kind: f.kind }))
  ];
}

/** Formats a cell for display. */
export function formatCell(kind: FieldKind, value: string | number | undefined): string {
  if (value === undefined || value === '') return '—';
  if (kind === 'money') return `INR ${Number(value).toLocaleString('en-US', { maximumFractionDigits: 0 })}`;
  if (kind === 'percent') return `${Number(value).toLocaleString('en-US', { maximumFractionDigits: 1 })}%`;
  if (kind === 'number') return Number(value).toLocaleString('en-US', { maximumFractionDigits: 2 });
  if (kind === 'date') {
    const d = new Date(`${String(value).slice(0, 10)}T00:00:00Z`);
    return Number.isNaN(d.getTime()) ? String(value) : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
  }
  return String(value);
}

/** Switches the data source and drops fields, filters and grouping the new source does not have. Returns the number of fields removed. */
export function applySource(def: ReportDefinition, sourceKey: string): number {
  def.sourceKey = sourceKey;
  const baseKeys = new Set(groupsOf(sourceKey).flatMap((g) => g.fields).map((f) => f.key));
  def.calcFields = def.calcFields.filter((c) => baseKeys.has(c.left) && baseKeys.has(c.right));
  const keys = new Set([...baseKeys, ...def.calcFields.map((c) => c.key)]);
  const before = def.fields.length;
  def.fields = def.fields.filter((k) => keys.has(k));
  def.filters = def.filters.filter((f) => keys.has(f.field));
  if (def.groupBy && !keys.has(def.groupBy)) def.groupBy = '';
  if (def.sortBy && def.sortBy !== COUNT_KEY && !keys.has(def.sortBy)) def.sortBy = '';
  if (def.chartValue && def.chartValue !== COUNT_KEY && !keys.has(def.chartValue)) def.chartValue = '';
  return before - def.fields.length;
}

/** Removes a selected field and anything that depends on it. */
export function removeField(def: ReportDefinition, key: string): void {
  def.fields = def.fields.filter((k) => k !== key);
  if (def.groupBy === key) def.groupBy = '';
  if (def.sortBy === key) def.sortBy = '';
  if (def.chartValue === key) def.chartValue = '';
}

// ----- Report runner (filters, calculated fields, grouping, aggregation, sort, row limit) -----

/** Report output before any preview limit. */
export interface ReportRun {
  columns: PreviewColumn[];
  /** Output rows up to the report's row limit */
  rows: ReportRow[];
  /** Rows (or groups) matching the filters before the row limit */
  matched: number;
  /** Chart axes: label (text) column and value (numeric) column, '' when the report cannot be charted */
  labelKey: string;
  valueKey: string;
  title: string;
  /** True when the visualization is a chart with both axes */
  chart: boolean;
}

export function calcValue(c: CalcField, row: ReportRow): number {
  const a = Number(row[c.left]) || 0;
  const b = Number(row[c.right]) || 0;
  const ops: Record<CalcOperator, number> = { '+': a + b, '-': a - b, '×': a * b, '÷': b === 0 ? 0 : a / b };
  const v = ops[c.op] ?? 0;
  return Math.round(v * 100) / 100;
}

function matches(field: FieldDef, f: ReportFilter, raw: string | number | undefined): boolean {
  const value = f.value.trim();
  if (isNumeric(field.kind)) {
    const a = Number(raw);
    const b = Number(value);
    switch (f.op) {
      case '=': return a === b;
      case '≠': return a !== b;
      case '>': return a > b;
      case '<': return a < b;
      case '≥': return a >= b;
      case '≤': return a <= b;
      default: return a === b;
    }
  }
  if (field.kind === 'date') {
    const a = String(raw ?? '').slice(0, 10);
    const b = value.slice(0, 10);
    return f.op === 'before' ? a < b : f.op === 'after' ? a > b : a === b;
  }
  const a = String(raw ?? '').toLowerCase();
  const b = value.toLowerCase();
  return f.op === 'contains' ? a.includes(b) : f.op === 'not equals' ? a !== b : a === b;
}

function aggregateValues(values: number[], how: Aggregate): number {
  if (!values.length) return 0;
  const total = values.reduce((a, b) => a + b, 0);
  const v = how === 'Average' ? total / values.length : how === 'Min' ? Math.min(...values) : how === 'Max' ? Math.max(...values) : total;
  return Math.round(v * 100) / 100;
}

function compareCells(x: string | number | undefined, y: string | number | undefined): number {
  if (typeof x === 'number' && typeof y === 'number') return x - y;
  return String(x ?? '').localeCompare(String(y ?? ''), 'en', { numeric: true });
}

/** Chart axes the way the report definition sends them (see toApiDefinition): group / first text column against the chart value. */
export function chartAxes(def: ReportDefinition, columns: PreviewColumn[]): { label: PreviewColumn | undefined; value: PreviewColumn | undefined } {
  const label = def.groupBy ? columns[0] : columns.find((c) => !isNumeric(c.kind));
  const value = columns.find((c) => c.key === def.chartValue && isNumeric(c.kind)) ?? columns.find((c) => isNumeric(c.kind));
  return { label, value };
}

/** Runs the definition against the source rows (every row carries every field of every data source). */
export function runReport(def: ReportDefinition, source: ReportRow[], defaultRowLimit = 1000): ReportRun {
  const columns = outputColumns(def);
  const baseKeys = new Set(groupsOf(def.sourceKey).flatMap((g) => g.fields).map((f) => f.key));

  // Calculated fields first: filters, grouping and sorting may use them
  let rows: ReportRow[] = source.map((r) => {
    const row: ReportRow = { ...r };
    for (const c of def.calcFields) row[c.key] = calcValue(c, row);
    return row;
  });

  for (const f of def.filters) {
    const field = fieldOf(def, f.field);
    if (!field || filterError(def, f)) continue;
    if (field.group !== 'calculated' && !baseKeys.has(field.key)) continue;
    rows = rows.filter((r) => matches(field, f, r[f.field]));
  }

  const group = def.groupBy ? fieldOf(def, def.groupBy) : undefined;
  if (group) {
    const buckets = new Map<string, ReportRow[]>();
    for (const r of rows) {
      const k = String(r[group.key] ?? '');
      const list = buckets.get(k);
      if (list) list.push(r);
      else buckets.set(k, [r]);
    }
    const how: Aggregate = def.aggregate || 'Sum';
    rows = [...buckets.values()].map((list) => {
      const out: ReportRow = { [group.key]: list[0][group.key] ?? '', [COUNT_KEY]: list.length };
      for (const c of columns.slice(2)) out[c.key] = aggregateValues(list.map((r) => Number(r[c.key]) || 0), how);
      return out;
    });
  }

  if (def.sortBy && (group ? columns.some((c) => c.key === def.sortBy) : def.sortBy !== COUNT_KEY)) {
    const dir = def.sortDir === 'asc' ? 1 : -1;
    const key = def.sortBy;
    rows = [...rows].sort((a, b) => compareCells(a[key], b[key]) * dir);
  }

  const matched = rows.length;
  rows = rows.slice(0, def.rowLimit ?? defaultRowLimit).map((r) => {
    const out: ReportRow = {};
    for (const c of columns) out[c.key] = r[c.key] ?? '';
    return out;
  });

  const { label, value } = chartAxes(def, columns);
  const chart = def.viz !== 'Table' && !!label && !!value;
  const title = label && value ? `${value.label.replace(/ \((sum|average|min|max)\)$/, '')} by ${label.label}` : 'Report preview';
  return { columns, rows, matched, labelKey: label?.key ?? '', valueKey: value?.key ?? '', title, chart };
}
