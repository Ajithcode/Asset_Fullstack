import { finPage } from '../pages';
import { Column, FinPageConfig, Kpi, LayoutRow, Row, Widget, WidgetDef } from '../shared/fin.models';
import { ScreenDto, Summary } from './fin-api.service';
import { PeriodChoice, periodKind, showDay, showTime } from './fin-dates';
import { LIVE_SPECS, LiveContext, LiveSpec } from './live-specs';
import { VALUATION_PAGES } from './valuation-pages';

/** The column with the service's own key of a row; not shown */
export const KEY = 'key';

/** Names every amount in the service's currency and every "YTD" after the period on show. Record data is never touched. */
export function relabel(currency: string, period: string, slug: string): (s: string) => string {
  const ytd = periodKind(slug) === 'range' && period !== 'This Year';
  return (s) => {
    let t = s;
    if (currency !== 'INR') t = t.replace(/\(INR(?=[)/])/g, `(${currency}`).replace(/\bINR (?=[(\d-])/g, `${currency} `);
    return ytd ? t.replace(/\(YTD\)/g, `(${period})`) : t;
  };
}

function relabelWidget(w: Widget, t: (s: string) => string): Widget {
  switch (w.type) {
    case 'register': return w;
    case 'pair': return { ...w, items: w.items.map((x) => relabelWidget(x, t)) };
    case 'combo': return { ...w, title: t(w.title), yTitle: w.yTitle && t(w.yTitle), series: w.series.map((s) => ({ ...s, name: t(s.name) })) };
    case 'donut': return { ...w, title: t(w.title), center: t(w.center), centerLabel: w.centerLabel && t(w.centerLabel) };
    case 'table': return { ...w, title: t(w.title), columns: w.columns.map((c) => ({ ...c, label: t(c.label) })) };
    case 'kv':
      return {
        ...w, fields: w.fields.map((f) => ({ ...f, label: t(f.label), value: typeof f.value === 'string' && /^INR [(\d-]/.test(f.value) ? t(f.value) : f.value })),
        footer: w.footer && { ...w.footer, value: t(w.footer.value) }
      };
    case 'formula': return { ...w, lines: w.lines.map(t), result: t(w.result) };
    default: return w;
  }
}

/** Fills a widget with the service's figures: found by its id, title, the title before " – ", or its type. */
function patch(w: Widget, spec: LiveSpec, s: Summary, c: LiveContext, row: Row | null, rows: Row[]): Widget | null {
  if (w.type === 'pair') return { ...w, items: w.items.map((x) => patch(x, spec, s, c, row, rows)).filter((x): x is Widget => !!x) };
  const title = 'title' in w ? w.title : '';
  const p = [w.id, title, title.split(' – ')[0], w.type].map((k) => (k ? spec.widgets?.[k] : undefined)).find((x) => !!x);
  return p ? p(w, s, c, row, rows) : w;
}

const designed = (slug: string): FinPageConfig => VALUATION_PAGES[slug]?.() ?? finPage(slug)!;

/** The column that names a row, e.g. assetId or workOrder */
export const idFieldOf = (slug: string): string => designed(slug).register?.idKey ?? '';

/** The page as designed, without any figures. */
function base(slug: string): FinPageConfig {
  const config = designed(slug);
  const reg = config.register;
  if (!reg) return config;
  const extra = LIVE_SPECS[slug].extraColumns ?? [];
  return {
    ...config,
    register: {
      ...reg, columns: [...reg.columns, ...extra], rows: [], idKey: KEY, card: reg.card,
      // The service has already picked the rows of the date range, worked out the calculated columns and knows the defaults
      dateKey: undefined, compute: undefined, defaults: undefined
    }
  };
}

export interface LiveInput {
  slug: string;
  choices: PeriodChoice[];
  /** null while loading or when it failed */
  screen: ScreenDto | null;
  rows: Row[];
  context: LiveContext;
}

/** The page with the figures of the service. Without them every figure is "-" and every chart and table is empty. */
export function liveConfig({ slug, choices, screen, rows, context }: LiveInput): FinPageConfig {
  const config = base(slug);
  const spec = LIVE_SPECS[slug];
  const t = relabel(context.currency, context.period, slug);
  const s = screen?.summary;
  const values: Partial<Kpi>[] = s ? spec.kpis(s, context) : [];
  const kpis = config.kpis.map((k, i): Kpi => {
    const { label, icon, tone } = k;
    return s ? { ...k, sub: undefined, suffix: undefined, ...values[i], label: t(values[i]?.label ?? label) } : { label: t(label), icon, tone, value: '-' };
  });
  const fill = (def: WidgetDef): WidgetDef => {
    if (typeof def !== 'function' && def.type === 'register') return def;
    return (row, all) => {
      const w = typeof def === 'function' ? def(row, all) : def;
      const filled = w && (s ? patch(w, spec, s, context, row, all) : empty(w));
      return filled && relabelWidget(filled, t);
    };
  };
  const layout = (list: LayoutRow[]): LayoutRow[] => list.map((r) => ({ cols: r.cols, cells: r.cells.map((cell) => cell.map(fill)) }));
  return {
    ...config, kpis,
    period: choices.length ? { ...config.period, options: choices.map((c) => c.option) } : undefined,
    subtitle: config.subtitle + leftOut(screen),
    register: config.register && { ...config.register, rows, columns: config.register.columns.map((c) => ({ ...c, label: t(c.label) })) },
    layout: layout(config.layout),
    tabs: config.tabs.map((tab) => (tab.view.kind === 'layout' ? { ...tab, view: { kind: 'layout', rows: layout(tab.view.rows) } } : tab))
  };
}

function empty(w: Widget): Widget {
  switch (w.type) {
    case 'pair': return { ...w, items: w.items.map(empty) };
    case 'combo': return { ...w, labels: [], series: [] };
    case 'donut': return { ...w, slices: [], center: '-' };
    case 'table': return { ...w, rows: [], total: undefined };
    case 'hbars': return { ...w, rows: [] };
    case 'kv': return { ...w, fields: w.fields.map((f) => ({ ...f, value: '-' })), footer: w.footer && { ...w.footer, value: '-' } };
    case 'list': return { ...w, items: [] };
    default: return w;
  }
}

function leftOut(screen: ScreenDto | null): string {
  if (!screen?.unconverted?.length) return '';
  return ` Left out: ${screen.unconverted.map((u) => `${u.count} amount${u.count === 1 ? '' : 's'} in ${u.currency}`).join(', ')}, because there is no exchange rate.`;
}

/** The register columns of a screen, for the report builder */
export function liveColumns(slug: string): Column[] {
  return base(slug).register?.columns ?? [];
}

/** A row of the service as the screens show it */
export function toRow(dto: Record<string, unknown>, columns: Column[]): Row {
  const row: Row = {};
  for (const [k, v] of Object.entries(dto)) if (v === null || typeof v === 'string' || typeof v === 'number') row[k] = v;
  for (const c of columns) {
    if (c.type === 'date') row[c.key] = showDay(dto[c.key]);
    else if (c.type === 'datetime') row[c.key] = showTime(dto[c.key]);
  }
  return row;
}
