import { ApiChart, ApiDesign, ApiFilter, ApiMeasure } from '../reporting-store';
import { ChartKind, FilterRule, ReportKind } from './standard-custom.data';

/** A data source of the server with its fields */
export interface ApiField { key: string; label: string; type: string; groupable: boolean; isList: boolean; values: string[] | null; operators: string[] }
export interface ApiSource { key: string; name: string; libraryModule: string; dateField: string | null; fields: ApiField[] }

/** What the builder edits (its form holds more: what the preview shows, the schedule) */
export interface DesignForm {
  name: string;
  description: string;
  module: string;
  kind: ReportKind;
  source: string;
  dateRange: string;
  fields: string[];
  filters: FilterRule[];
  groupBy: string;
  summary: string;
  measureField: string;
  chart: ChartKind;
  visibility: string;
}

export const ALL_DATES = 'All Dates';
export const OPERATOR_LABELS: Record<string, string> = {
  eq: 'equals', ne: 'not equals', in: 'is one of', notIn: 'is none of', contains: 'contains', startsWith: 'starts with', gt: 'greater than', gte: 'at least', lt: 'less than', lte: 'at most',
  between: 'between', isEmpty: 'is empty', isNotEmpty: 'is not empty', lastDays: 'in the last … days', nextDays: 'in the next … days', beforeNow: 'in the past', afterNow: 'in the future'
};
export const NO_VALUE = ['isEmpty', 'isNotEmpty', 'beforeNow', 'afterNow'];
export const SUMMARY_FUNCTIONS: Record<string, string> = { Count: 'count', Sum: 'sum', Average: 'avg', Min: 'min', Max: 'max', 'Count (distinct)': 'countDistinct' };
const BUCKETS = ['day', 'week', 'month', 'quarter', 'year'];

/** The builder's date ranges as filters that move with the calendar */
const RANGES: Record<string, Omit<ApiFilter, 'field'>> = {
  'Last 7 Days': { operator: 'lastDays', value: '7' },
  'Last 30 Days': { operator: 'lastDays', value: '30' },
  'This Month': { operator: 'gte', value: 'monthStart' },
  'Last Quarter': { operator: 'between', value: 'lastQuarterStart', valueTo: 'lastQuarterEnd' },
  'Year to Date': { operator: 'gte', value: 'yearStart' }
};
const CHART_TYPES: Record<ChartKind, string> = { 'Donut + Bar': 'Donut', Bar: 'Column', Line: 'Line', 'Table only': 'Table' };

export function chartKindOf(type: string | null | undefined): ChartKind {
  if (type === 'Donut' || type === 'Pie') return 'Donut + Bar';
  if (type === 'Column' || type === 'Bar' || type === 'HorizontalBar') return 'Bar';
  return type === 'Line' || type === 'Area' ? 'Line' : 'Table only';
}

export const needsValue = (operator: string): boolean => !NO_VALUE.includes(operator);

/** Fields to group by; dates by their period */
export function groupChoices(source: ApiSource | undefined, chosen: string): { value: string; label: string }[] {
  const all = (source?.fields ?? []).filter((f) => f.groupable && !f.isList).flatMap((f) =>
    f.type === 'Date' ? BUCKETS.map((b) => ({ value: `${f.key}:${b}`, label: `${f.label} (${b})` })) : [{ value: f.key, label: f.label }]);
  return [{ value: '', label: 'No grouping (totals only)' }, ...all, ...(chosen && !all.some((g) => g.value === chosen) ? [{ value: chosen, label: chosen }] : [])];
}

/** Fields the chosen summary can be of */
export function measureFields(source: ApiSource | undefined, summary: string): ApiField[] {
  const fields = (source?.fields ?? []).filter((f) => !f.isList);
  if (summary === 'Sum' || summary === 'Average') return fields.filter((f) => f.type === 'Number');
  if (summary === 'Min' || summary === 'Max') return fields.filter((f) => f.type === 'Number' || f.type === 'Date');
  return summary === 'Count' ? [] : fields;
}

const textOf = (f: ApiFilter): string => (f.values?.length ? f.values.join(', ') : f.valueTo ? `${f.value ?? ''}, ${f.valueTo}` : f.value ?? '');

/** A saved design in the builder's form */
export function designToForm(design: ApiDesign, module: string, kind: ReportKind, source: ApiSource | undefined): DesignForm {
  const range = Object.keys(RANGES).find((name) => design.filters.some((f) => isRange(f, name, source)));
  const measure = design.measures[0];
  return {
    name: design.name, description: design.description ?? '', module, kind, source: design.source, dateRange: range ?? ALL_DATES,
    fields: design.columns.map((c) => c.field),
    filters: design.filters.filter((f) => !range || !isRange(f, range, source)).map((f) => ({ field: f.field, operator: f.operator, value: textOf(f), raw: f })),
    groupBy: design.groupBy[0] ?? '', summary: Object.keys(SUMMARY_FUNCTIONS).find((s) => SUMMARY_FUNCTIONS[s] === measure?.function) ?? 'Count', measureField: measure?.field ?? '',
    chart: chartKindOf(design.chart?.type), visibility: design.visibility
  };
}

function isRange(f: ApiFilter, name: string, source: ApiSource | undefined): boolean {
  const range = RANGES[name]!;
  return !!source?.dateField && f.field === source.dateField && !f.parameter && f.operator === range.operator && f.value === range.value && (f.valueTo ?? null) === (range.valueTo ?? null);
}

/**
 * The form as the server saves it. What the form doesn't show of the design it was opened from (questions asked when it
 * runs, further groups and totals, column names, sorting, row limit) is kept as long as it still fits.
 */
export function formToCommand(form: DesignForm, source: ApiSource | undefined, base: ApiDesign | null): Record<string, unknown> {
  const from = base && base.source === form.source ? base : null;
  const grouped = form.kind !== 'Tabular';
  const filters: ApiFilter[] = form.filters.filter((r) => r.raw?.parameter || !needsValue(r.operator) || r.value.trim()).map((r) => {
    const raw = r.raw;
    if (raw && raw.field === r.field && raw.operator === r.operator && textOf(raw) === r.value) return raw;
    return { field: r.field, operator: r.operator, value: needsValue(r.operator) ? r.value.trim() : null };
  });
  const range = RANGES[form.dateRange];
  if (range && source?.dateField) filters.push({ field: source.dateField, ...range });

  const fn = SUMMARY_FUNCTIONS[form.summary] ?? 'count';
  const field = fn === 'count' ? null : form.measureField || null;
  const first = from?.measures[0];
  const measure: ApiMeasure = first && first.function === fn && (first.field ?? null) === field ? first : { function: fn, field };
  const keyOf = (m: ApiMeasure) => m.key ?? (m.function === 'count' ? 'count' : `${m.function}_${m.field}`);
  const measures = grouped ? [measure, ...(from?.measures.slice(1) ?? []).filter((m) => keyOf(m) !== keyOf(measure))] : [];
  const groupBy = grouped ? [...(form.groupBy ? [form.groupBy] : []), ...(form.groupBy ? from?.groupBy.slice(1) ?? [] : []).filter((g) => g !== form.groupBy)] : [];

  const sortable = grouped ? [...groupBy, ...groupBy.map((g) => g.replace(':', '_')), ...measures.map(keyOf)] : (source?.fields ?? []).map((f) => f.key);
  const sameShape = !!from && from.groupBy[0] === groupBy[0] && measure === first;
  const chart: ApiChart = grouped ? (sameShape && from?.chart && chartKindOf(from.chart.type) === form.chart ? from.chart : { type: CHART_TYPES[form.chart] }) : { type: 'Table' };
  return {
    name: form.name.trim(), description: form.description.trim(), module: form.module || null, source: form.source, reportType: form.kind, visibility: form.visibility,
    columns: form.fields.map((key) => from?.columns.find((c) => c.field === key) ?? { field: key }), filters,
    parameters: (from?.parameters ?? []).filter((p) => filters.some((f) => f.parameter === p.name)),
    groupBy, measures, sort: (from?.sort ?? []).filter((s) => sortable.includes(s.field)), rowLimit: from?.rowLimit ?? null,
    // One figure without a group can't be drawn as a chart of groups
    chart: grouped && !groupBy.length && ['Donut', 'Column', 'Line'].includes(chart.type) ? { type: 'Kpi' } : chart
  };
}
