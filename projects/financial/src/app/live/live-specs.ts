import { C, LILAC, MONTHS_FY, bars, line } from '../pages/common';
import { ChartSlice, RA_SERIES_COLORS } from '../shared/charts';
import { CellValue, Column, Kpi, KvField, Row, TableCol, Widget } from '../shared/fin.models';
import { formatCell } from '../shared/fin-format';
import { ScheduleDto, Summary } from './fin-api.service';
import { monthLabels, monthText } from './fin-dates';

// What the service's figures mean on each screen. The layout, titles and icons stay those of the page config; only values are filled in.
// A figure the service doesn't know (null) is shown as "-", never as 0.

/** What a screen needs besides its summary. */
export interface LiveContext {
  /** Currency of all amounts */
  currency: string;
  /** "This Year", "Last Quarter", "FY 2027" … */
  period: string;
  documents: (row: Row) => { name: string; url: string }[];
  /** Depreciation schedule of the selected method: undefined while loading */
  schedule: (method: string) => ScheduleDto | string | undefined;
}

export type Patch = (widget: Widget, s: Summary, c: LiveContext, row: Row | null, rows: Row[]) => Widget | null;

export interface LiveSpec {
  /** In the order of the page's key figures */
  kpis: (s: Summary, c: LiveContext) => Partial<Kpi>[];
  /** By widget id, title (or its part before " – "), or type */
  widgets?: Record<string, Patch>;
  /** Fields of the form and of the exports that the page has no column for */
  extraColumns?: Column[];
  /** Choices of the form that depend on today; null = free text */
  options?: () => Record<string, string[] | null>;
}

type Num = number | null | undefined;
const known = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
const int = (v: Num): string => (known(v) ? formatCell(v, 'int') : '-');
const pct = (v: Num): string => (known(v) ? `${v.toFixed(1)}%` : '-');
const signedPct = (v: Num): string => (known(v) ? formatCell(v, 'change') : '-');
const money = (c: LiveContext, v: Num, type: 'money' | 'decimal' | 'gainloss' = 'money'): string => (known(v) ? `${c.currency} ${formatCell(v, type)}` : '-');
const unit = (v: Num, text: string, type: 'int' | 'dec1' = 'int'): string => (known(v) ? `${formatCell(v, type)} ${text}` : '-');
const some = (n: Num, text: string): string | undefined => (known(n) && n > 0 ? `${int(n)} ${text}` : undefined);
const text = (v: unknown): string => (v === null || v === undefined || v === '' ? '-' : String(v));

// ----- widgets

const chart = (w: Widget, labels: string[], series: ReturnType<typeof bars>[], over: object = {}): Widget => ({ ...w, labels, series, ...(labels.length > 12 ? { showValues: false } : {}), ...over }) as Widget;
const table = (w: Widget, rows: CellValue[][], total?: CellValue[]): Widget => ({ ...w, rows, total: rows.length ? total : undefined }) as Widget;
const donut = (w: Widget, slices: ChartSlice[], center: string): Widget => ({ ...w, slices: slices.filter((x) => x.value > 0), center }) as Widget;
const slice = (name: string, value: Num, color: string): ChartSlice => ({ name, value: value ?? 0, color });

/** Replaces the values of some fields, by their label */
const fields = (w: Widget, values: Record<string, CellValue>, over: object = {}): Widget =>
  (w.type === 'kv' ? { ...w, fields: w.fields.map((f): KvField => (f.label in values ? { ...f, value: values[f.label] } : f)), ...over } : w) as Widget;

/** The five largest, and the rest together */
function topSlices(list: { name: string; amount: Num }[]): ChartSlice[] {
  const sorted = list.filter((x) => known(x.amount) && x.amount > 0).sort((a, b) => b.amount! - a.amount!);
  const shown = sorted.length > 6 ? sorted.slice(0, 5) : sorted;
  const rest = sorted.slice(shown.length).reduce((t, x) => t + x.amount!, 0);
  const slices = shown.map((x, i) => slice(x.name, x.amount, RA_SERIES_COLORS[i]));
  return rest ? [...slices, slice('Others', rest, C.grey)] : slices;
}

/** Month by month; by year when there are more than two years of months. `figures` picks what to add up. */
export function timeline(list: Record<string, unknown>[], figures: string[], monthKey = 'month'): { labels: string[]; values: number[][] } {
  const months = list.map((x) => String(x[monthKey]));
  const at = (x: Record<string, unknown>, f: string) => (known(x[f]) ? x[f] : 0);
  if (months.length <= 24) return { labels: monthLabels(months), values: figures.map((f) => list.map((x) => at(x, f))) };
  const years = [...new Set(months.map((m) => m.slice(0, 4)))];
  return { labels: years, values: figures.map((f) => years.map((y) => list.filter((_, i) => months[i].startsWith(y)).reduce((t, x) => t + at(x, f), 0))) };
}

const rightMax = (values: number[], least = 10) => Math.max(least, Math.ceil(Math.max(0, ...values) * 1.3));

/** Bars of an amount with a line of a quantity; no bars when the total isn't known, because they would all read 0 */
const trend = (amount: string, amountLabel: string, count: string, countLabel: string, least?: number, monthKey?: string, total = 'totalCost'): Patch => (w, s) => {
  const t = timeline(s['monthly'], [amount, count], monthKey);
  const quantity = line(countLabel, t.values[1]);
  return chart(w, t.labels, known(s[total]) ? [bars(amountLabel, t.values[0]), quantity] : [quantity], { rightMax: rightMax(t.values[1], least) });
};

/** Gains and losses side by side: the chart has no room below zero */
const upAndDown = (up: string, down: string): Patch => (w, s) => {
  const t = timeline(s['monthly'], ['amount'], 'name');
  return chart(w, t.labels, [bars(up, t.values[0].map((v) => Math.max(0, v)), C.green), bars(down, t.values[0].map((v) => Math.max(0, -v)), C.red)]);
};

const byCategory = (total: string): Patch => (w, s, c) => donut(w, topSlices(s['byCategory']), money(c, s[total]));

const sumOf = (list: Num[]): number | null => (list.some(known) ? list.reduce<number>((t, v) => t + (v ?? 0), 0) : null);

/** Parts of a cost, and what is not in any of them */
function parts(w: Widget, row: Row, list: [string, string][], totalLabel: string): Widget {
  const cost = row['cost'] as Num;
  const amounts = list.map(([, key]) => row[key] as Num);
  const rows: CellValue[][] = list.map(([label], i) => [label, amounts[i] ?? null]);
  const split = sumOf(amounts);
  if (known(cost) && split !== null && cost - split > 0.005) rows.push(['Not broken down', cost - split]);
  return table(w, rows, [totalLabel, cost ?? null]);
}

const books = (nbvFirst: boolean): Record<string, Patch> => ({
  trend: (w, s) => {
    const years: Summary[] = s['years'];
    const labels = years.map((y) => y['label']);
    const share = (v: number, y: Summary) => (y['cost'] ? Math.round((v / y['cost']) * 1000) / 10 : 0);
    if (nbvFirst) return chart(w, labels, [bars('Net Book Value (INR)', years.map((y) => y['netBookValue'])), line('NBV % of Cost', years.map((y) => share(y['netBookValue'], y)))]);
    const series = [bars('Accumulated Depreciation', years.map((y) => y['accumulated']))];
    return chart(w, labels, w.type === 'combo' && w.rightPercent ? [...series, line('% of Depreciation', years.map((y) => share(y['accumulated'], y)))] : series);
  },
  summary: (w, s) =>
    table(w, s['categories'].map((x: Summary) => [x['category'], x['cost'], x['accumulated'], x['netBookValue'], x['percentDepreciated']]), ['Total', s['cost'], s['accumulatedDepreciation'], s['netBookValue'], s['percentDepreciated']]),
  byCategory: (w, s) =>
    table(w, s['categories'].map((x: Summary) => [x['category'], x['cost'], x['accumulated'], x['netBookValue'], x['cost'] ? Math.round((x['netBookValue'] / x['cost']) * 1000) / 10 : null]),
      ['Total', s['cost'], s['accumulatedDepreciation'], s['netBookValue'], s['netBookValuePercent']]),
  'Accumulated Depreciation Rollforward (INR)': (w, s) =>
    // Each year starts from the close of the one before; the opening of the first year is not known here
    table(w, s['years'].map((y: Summary, i: number) => {
      const before = i ? s['years'][i - 1]['accumulated'] : null;
      return [y['label'], before, before === null ? null : y['accumulated'] - before, y['accumulated']];
    }))
});

const costOf = (t: Summary): [string, Num][] => [['Maintenance', t['maintenance']], ['Energy', t['energy']], ['Labor', t['labor']], ['Spare Parts', t['parts']], ['Downtime', t['downtime']]];

const KIND: Record<string, string> = { Preventive: 'Preventive Maintenance', Corrective: 'Corrective Maintenance', 'Condition-based': 'Condition-based / Inspection' };


export const LIVE_SPECS: Record<string, LiveSpec> = {
  'accumulated-depreciation': {
    kpis: (s, c) => [
      { value: int(s['assets']), sub: some(s['assetsWithoutCost'], 'more without a cost') }, { value: money(c, s['cost']) }, { value: money(c, s['accumulatedDepreciation']) }, { value: pct(s['percentDepreciated']) },
      { value: money(c, s['netBookValue']) }, { value: c.period }
    ],
    widgets: books(false),
    extraColumns: [{ key: 'asOf', label: 'Opening Balance Date', type: 'date', hidden: true }]
  },
  'net-book-value': {
    kpis: (s, c) => [
      { value: int(s['assets']), sub: some(s['assetsWithoutCost'], 'more without a cost') }, { value: money(c, s['cost']) }, { value: money(c, s['accumulatedDepreciation']) }, { value: money(c, s['netBookValue']) },
      { value: pct(s['netBookValuePercent']) }, { value: c.period }
    ],
    widgets: { ...books(true), 'Asset NBV Details': (w, _s, c) => fields(w, { 'As of Date': c.period }),
      // Revaluation and impairment are part of the book value too
      Calculation: (w, _s, c, r) => (w.type === 'formula' && r
        ? {
            ...w,
            lines: [
              `= Capitalized Cost – Accumulated Depreciation${r['revaluation'] ? ' + Revaluation' : ''}${r['impairment'] ? ' – Impairment' : ''}`,
              `= ${money(c, r['capitalizedCost'] as Num)} – ${money(c, r['accumDep'] as Num)}${r['revaluation'] ? ` + ${money(c, r['revaluation'] as Num, 'gainloss')}` : ''}${r['impairment'] ? ` – ${money(c, r['impairment'] as Num)}` : ''}`
            ]
          }
        : w) },
    extraColumns: [{ key: 'asOf', label: 'Opening Balance Date', type: 'date', hidden: true }]
  },
  'depreciation-method': {
    kpis: (s, c) => [
      { value: int(s['assets']) }, { value: money(c, s['cost']) }, { value: money(c, s['accumulatedDepreciation']) }, { value: money(c, s['netBookValue']) }, { value: money(c, s['depreciationThisYear']) },
      // There is no run to wait for: the figures are worked out when they are asked for
      { value: 'Calculated', sub: `(${c.period})` }
    ],
    widgets: {
      details: (w, _s, _c, r) => fields(w, { 'Residual Value (%)': known(r?.['residual']) ? `${r!['residual'].toFixed(2)} %` : 'As per Asset Type' }),
      preview: (w, _s, c, r) => {
        const d = c.schedule(String(r?.['name'] ?? ''));
        if (!d || typeof d === 'string') return chart(w, [], [], { title: `Depreciation Preview – ${d ?? 'loading…'}` });
        return chart(w, d.years.map((y) => String(y.year)), [bars('Depreciation', d.years.map((y) => y.depreciation), C.purple), bars('Book Value', d.years.map((y) => y.closing), LILAC)],
          { title: `Depreciation Preview – ${d.assetId} (${text(d.assetName)})`, showValues: false });
      },
      schedule: (w, _s, c, r) => {
        const d = c.schedule(String(r?.['name'] ?? ''));
        if (!d || typeof d === 'string') return { ...table(w, []), title: `Depreciation Schedule – ${d ?? 'loading…'}` } as Widget;
        const last = d.years.at(-1);
        const rows = d.years.map((y) => [String(y.year), y.opening, y.depreciation, y.accumulated, y.closing]);
        const title = `Depreciation Schedule – ${d.assetId} (${text(r?.['name'])})${d.problem ? `: ${d.problem}` : ''}`;
        return { ...table(w, rows, last && [`Total (${rows.length} Years)`, null, last.accumulated, last.accumulated, last.closing]), title } as Widget;
      }
    }
  },
  'acquisition-cost': {
    kpis: (s, c) => [
      { value: int(s['assets']) }, { value: money(c, s['totalCost']) }, { value: money(c, s['last24Months']) }, { value: money(c, s['averageCost']) }, { value: money(c, s['capexLast24Months']) },
      { value: money(c, s['nonCapexLast24Months']) }
    ],
    widgets: {
      details: (w, _s, _c, r) => fields(w, { Currency: text(r!['purchaseCurrency']), 'Exchange Rate': known(r!['exchangeRate']) ? r!['exchangeRate'].toFixed(4) : '-' }),
      breakdown: (w, _s, _c, r) =>
        table(w, [['Base Purchase Price', r!['basePrice'] ?? null], ['Delivery & Transportation', r!['deliveryCost'] ?? null], ['Installation & Commissioning', r!['commissioningCost'] ?? null],
          ['Other Charges (Testing, Training)', r!['otherCharges'] ?? null]], ['Total Acquisition Cost', r!['cost'] ?? null]),
      Capitalization: (w, _s, c, r) =>
        fields(w, {
          'Asset Life': known(r!['usefulLife']) ? `${r!['usefulLife']} Years` : '-', 'Depreciation Method': text(r!['method']),
          'Residual Value': known(r!['residualValue']) ? `${money(c, r!['residualValue'])}${known(r!['residualPercent']) ? ` (${r!['residualPercent']}%)` : ''}` : '-'
        }),
      list: (w, _s, c, r) => {
        const docs = c.documents(r!);
        return { ...w, title: `Attached Documents (${docs.length})`, items: docs.map((d) => ({ title: d.name, url: d.url })) } as Widget;
      }
    },
    extraColumns: [
      { key: 'deliveryCost', label: 'Delivery & Transportation (INR)', type: 'money', hidden: true }, { key: 'commissioningCost', label: 'Installation & Commissioning (INR)', type: 'money', hidden: true },
      { key: 'otherCharges', label: 'Other Charges (Testing, Training) (INR)', type: 'money', hidden: true }
    ]
  },
  'installation-cost': {
    kpis: (s, c) => {
      const share = (n: number) => (s['installations'] ? ` (${((n / s['installations']) * 100).toFixed(1)}%)` : '');
      const count = (n: number) => ({ value: int(n), suffix: share(n) });
      return [{ value: int(s['installations']) }, { value: money(c, s['totalCost']) }, { value: money(c, s['last24Months']) }, { value: money(c, s['averageCost']) }, count(s['completed']), count(s['inProgress']), count(s['delayed'])];
    },
    widgets: {
      'Cost Breakdown (INR)': (w, _s, _c, r) =>
        parts(w, r!, [['Site Preparation', 'sitePreparation'], ['Installation (Labor)', 'laborComponent'], ['Commissioning & Testing', 'testing'], ['Misc. (Consumables, Travel, etc.)', 'misc']], 'Total Installation Cost')
    },
    extraColumns: [
      { key: 'sitePreparation', label: 'Site Preparation (INR)', type: 'money', hidden: true }, { key: 'laborComponent', label: 'Installation (Labor) (INR)', type: 'money', hidden: true },
      { key: 'testing', label: 'Commissioning & Testing (INR)', type: 'money', hidden: true }, { key: 'misc', label: 'Misc. (INR)', type: 'money', hidden: true }
    ]
  },
  capitalization: {
    kpis: (s, c) => {
      const change = s['changePercent'] as Num;
      const tone = known(change) && change < 0 ? ({ tone: 'red', valueTone: 'bad' } as const) : ({ tone: 'green', valueTone: known(change) ? 'good' : undefined } as const);
      return [
        { value: int(s['capitalized']) }, { value: money(c, s['totalValue']) }, { value: money(c, s['last24Months']) }, { value: money(c, s['averageValue']) }, { value: signedPct(change), ...tone }, { value: int(s['notCapitalized']) }
      ];
    },
    widgets: {
      'Capitalization Details': (w, _s, _c, r) => fields(w, { 'Useful Life': known(r!['usefulLife']) ? `${r!['usefulLife']} Years` : '-' }),
      'Costing Breakdown': (w, _s, _c, r) =>
        w.type === 'table' ? table(w, w.rows.map((x, i) => [x[0], r![['acquisition', 'installation', 'other'][i]] ?? null]), ['Total Capitalized Cost', r!['capitalized'] ?? null]) : w,
      'Capitalization Audit Trail': (w, _s, _c, _r, rows) => (w.type === 'table' ? table(w, w.rows.map((x, i) => [...x.slice(0, 4), rows[i]['capitalized'] ?? null, x[5]])) : w),
      accounting: (w, _s, c, r) =>
        fields(w, { 'GL Account': text(r!['glAccount']), 'Capitalization Method': '-', 'Asset Class': text(r!['assetClass']), 'Book Value (as of today)': money(c, r!['bookValue'] as Num) }),
      link: (w, _s, _c, r) => fields(w, { 'Depreciation Profile': r!['method'] ? `${r!['method']}${known(r!['usefulLife']) ? ` – ${r!['usefulLife']} Years` : ''}` : '-' })
    }
  },
  'maintenance-cost': {
    kpis: (s, c) => [
      { value: money(c, s['totalCost']) }, { value: money(c, s['preventive']) }, { value: money(c, s['corrective']) }, { value: money(c, s['conditionBased']) }, { value: money(c, s['averagePerAsset']) },
      { value: pct(s['percentOfAssetValue']) }
    ],
    widgets: {
      byType: (w, s, c) => donut(w, [slice('Preventive', s['preventive'], C.green), slice('Corrective', s['corrective'], C.red), slice('Condition-based', s['conditionBased'], C.violet)], money(c, s['totalCost'])),
      trend: (w, s) => {
        const t = timeline(s['monthly'], ['amount'], 'name');
        const perYear = s['monthly'].length > 24 ? 1 : 12;
        const share = t.values[0].map((v) => (s['assetValue'] ? Math.round(((v * perYear) / s['assetValue']) * 1000) / 10 : 0));
        const series = [bars('Cost (INR)', t.values[0])];
        return chart(w, t.labels, s['assetValue'] ? [...series, line('Annualised % of Asset Value', share)] : series, { rightMax: Math.max(4, Math.ceil(Math.max(1, ...share)) + 1) });
      },
      top: (w, s) => table(w, s['topAssets'].map((a: Summary) => [a['assetName'], a['category'], a['cost']]))
    }
  },
  'spare-parts-costs': {
    kpis: (s, c) => {
      const low = s['atOrBelowReorderLevel'] as number;
      return [
        { value: money(c, s['totalCost']) }, { value: money(c, s['consumed']) }, { value: money(c, s['inStock']) }, { value: int(s['transactions']) }, { value: money(c, s['averagePerWorkOrder']) },
        { value: int(low), tone: low ? 'amber' : 'green', valueTone: low ? 'bad' : 'good' }
      ];
    },
    widgets: {
      'Spare Parts Cost Trend': trend('cost', 'Spare Parts Cost (INR)', 'quantity', '# of Parts Consumed', undefined, undefined, 'consumed'),
      'Spare Parts Cost by Category': byCategory('consumed'),
      recent: (w, s) => table(w, s['recent'].map((u: Summary) => [dayOf(u['date']), u['workOrder'], u['asset'], u['part'], u['quantity'], u['cost']]))
    }
  },
  'labor-cost': {
    kpis: (s, c) => [
      { value: money(c, s['totalCost']) }, { value: money(c, s['internal']) }, { value: money(c, s['external']) }, { value: unit(s['hours'], 'hrs') },
      { value: known(s['averageRate']) ? `${c.currency} ${s['averageRate'].toFixed(1)} /hr` : '-' }, { value: pct(s['percentOfOpex']) }
    ],
    widgets: {
      trend: trend('cost', 'Labor Cost (INR)', 'hours', 'Labor Hours'),
      byType: (w, s, c) => donut(w, [slice('Internal Labor', s['internal'], C.purple), slice('External Labor', s['external'], C.sky)], money(c, s['totalCost'])),
      breakdown: (w, s) =>
        table(w, s['breakdown'].map((x: Summary) => [KIND[x['type']] ?? x['type'], x['hours'], x['averageRate'], x['cost'], x['percent']]), ['Total', s['hours'], s['averageRate'], s['totalCost'], 100])
    },
    extraColumns: [{ key: 'date', label: 'Date', type: 'date', hidden: true }]
  },
  'energy-cost': {
    kpis: (s, c) => {
      const change = s['vsLastYearPercent'] as Num;
      const good = !known(change) || change <= 0;
      return [
        { value: money(c, s['totalCost']) }, { value: unit(s['consumption'], 'kWh'), sub: some(s['fuelLitres'], 'L of fuel') },
        { value: known(s['averageUnitCost']) ? `${c.currency} ${s['averageUnitCost'].toFixed(2)} /kWh` : '-' }, { value: unit(s['emissionsTonnes'], 'tCO₂e', 'dec1') }, { value: pct(s['percentOfOpex']) },
        { value: signedPct(change), tone: good ? 'green' : 'red', valueTone: known(change) ? (good ? 'good' : 'bad') : undefined }
      ];
    },
    widgets: {
      'Energy Cost Trend': trend('cost', 'Energy Cost (INR)', 'consumption', 'Consumption (kWh)', 1000),
      'Energy Cost by Asset Category': byCategory('totalCost'),
      details: (w, s, c, r) => {
        if (w.type !== 'kv') return w;
        const last = usage(s, r!)?.['months'].at(-1);
        const u = text(r!['unit']);
        const shown: Record<string, KvField> = {
          'This Year Consumption': { label: 'Consumption', value: unit(r!['consumption'] as Num, u) },
          'This Year Cost': { label: 'Cost', value: money(c, r!['energyCost'] as Num), highlight: true }
        };
        return {
          ...w,
          fields: w.fields.map((f) =>
            shown[f.label] ? { ...shown[f.label], label: `${c.period} ${shown[f.label].label}` }
              : f.label.endsWith(' Consumption') ? { label: last ? `${monthText(last['month'])} Consumption` : 'Last Month Consumption', value: last ? unit(last['consumption'], u) : '-' }
                : f)
        };
      },
      monthly: (w, s, _c, r) => {
        const months: Summary[] = usage(s, r!)?.['months'] ?? [];
        return table(w, months.map((m) => [monthText(m['month']), m['consumption'], known(m['cost']) && m['consumption'] ? m['cost'] / m['consumption'] : null, m['cost']]));
      }
    }
  },
  'downtime-cost': {
    kpis: (s, c) => [
      { value: money(c, s['totalCost']), sub: some(s['eventsWithoutCost'], 'events without a cost per hour') }, { value: unit(s['hours'], 'hrs', 'dec1') }, { value: int(s['events']) },
      { value: known(s['averageCostPerHour']) ? `${money(c, s['averageCostPerHour'])} /hr` : '-' }, { value: pct(s['availabilityPercent']) }, { value: unit(s['averageHoursPerEvent'], 'hrs', 'dec1') }
    ],
    widgets: {
      trend: trend('cost', 'Downtime Cost (INR)', 'hours', 'Downtime (hrs)'),
      byCause: (w, s, c) => donut(w, topSlices(s['byCause']), money(c, s['totalCost'])),
      summary: (w, s) =>
        table(w, s['byCategory'].map((x: Summary) => [x['category'], x['events'], x['hours'], x['averageCostPerHour'], x['cost'], x['percent']]),
          ['Total', s['events'], s['hours'], s['averageCostPerHour'], s['totalCost'], known(s['totalCost']) && s['totalCost'] > 0 ? 100 : null])
    }
  },
  'disposal-value': {
    kpis: (s, c) => [
      { value: money(c, s['totalValue']), sub: some(s['withoutValue'], 'without a value') }, { value: money(c, s['totalBookValue']) }, { value: money(c, s['gain']) }, { value: money(c, s['loss']) }, { value: int(s['assetsDisposed']) },
      { value: pct(s['percentOfAssets']) }
    ],
    widgets: {
      trend: trend('amount', 'Disposal Value (INR)', 'count', 'Assets Disposed', 5, 'name', 'totalValue'),
      byCategory: byCategory('totalValue'),
      summary: (w, s) => {
        const rows: Summary[] = s['byType'];
        return table(w, rows.map((x) => [x['type'], x['assets'], x['bookValue'], x['disposalValue'], x['gainLoss']]),
          ['Total', s['assetsDisposed'], s['totalBookValue'], s['totalValue'], sumOf(rows.map((x) => x['gainLoss']))]);
      }
    },
    extraColumns: [{ key: 'disposalCost', label: 'Cost of Disposal (INR)', type: 'money', hidden: true }]
  },
  'disposal-gain-loss': {
    kpis: (s, c) => [
      { value: int(s['assetsDisposed']), sub: some(s['inProgress'], 'in progress') }, { value: money(c, s['bookValue']) }, { value: money(c, s['disposalValue']) }, { value: money(c, s['gain']) }, { value: money(c, s['loss']) },
      { value: money(c, s['netGainLoss'], 'gainloss') }
    ],
    widgets: {
      trend: upAndDown('Net Gain (INR)', 'Net Loss (INR)'),
      byCategory: (w, s) => donut({ ...w, title: 'Disposals by Type', centerLabel: 'Assets' } as Widget, s['byType'].map((x: Summary, i: number) => slice(x['name'], x['count'], RA_SERIES_COLORS[i % 7])), int(s['assetsDisposed']))
    }
  },
  revaluation: {
    kpis: (s, c) => [
      { value: int(s['revaluations']) }, { value: int(s['approved']) }, { value: int(s['waiting']) }, { value: money(c, s['fairValue']) }, { value: money(c, s['netChange'], 'gainloss') }, { value: money(c, s['reserveEffect'], 'gainloss') }
    ],
    widgets: {
      trend: upAndDown('Increase (INR)', 'Decrease (INR)'),
      byCategory: (w, s, c) => {
        // Increases and decreases can't share a ring
        const up = s['byCategory'].filter((x: Summary) => x['amount'] > 0);
        return donut({ ...w, title: 'Increase by Category' } as Widget, topSlices(up), money(c, up.reduce((t: number, x: Summary) => t + x['amount'], 0)));
      }
    }
  },
  impairment: {
    kpis: (s, c) => [
      { value: int(s['tests']) }, { value: int(s['approved']) }, { value: int(s['waiting']) }, { value: int(s['assetsImpaired']) }, { value: money(c, s['impairmentLoss']) }, { value: pct(s['lossPercent']) }
    ],
    widgets: { trend: trend('amount', 'Impairment Loss (INR)', 'count', 'Assets', 5, 'name', 'impairmentLoss'), byCategory: byCategory('impairmentLoss') }
  },
  'total-cost-of-ownership': {
    kpis: (s, c) => {
      const t = s['totals'];
      const loose = s['notOnAnAsset'] as number;
      return [
        { value: money(c, t['tco']), sub: loose > 0.5 ? `${money(c, loose)} not linked to an asset` : undefined }, { value: int(s['assets']) }, { value: money(c, s['averagePerAsset']) }, { value: pct(t['opexPercent']) },
        { value: money(c, t['opex']) }, { value: money(c, t['capex']) }
      ];
    },
    widgets: {
      breakdown: (w, s, c) => {
        const t = s['totals'];
        return donut(w, [
          slice('Acquisition (Capex)', t['capex'], C.purple), slice('Maintenance Cost', t['maintenance'], C.blue), slice('Energy Cost', t['energy'], C.green), slice('Labor Cost', t['labor'], '#f5b700'),
          slice('Spare Parts', t['parts'], C.orange), slice('Downtime Cost', t['downtime'], C.pink)
        ], money(c, t['tco']));
      },
      trend: (w, s) => {
        const t = timeline(s['monthly'], ['total']);
        let sum = 0;
        return chart(w, t.labels, [bars('Total Cost (INR)', t.values[0]), line('Cumulative TCO (INR)', t.values[0].map((v) => (sum += v)))]);
      },
      byCategory: (w, s) => {
        const list: Summary[] = s['byCategory'];
        const total = sumOf(list.map((x) => x['amount']));
        return table(w, list.map((x) => [x['name'], x['amount'], total && known(x['amount']) ? (x['amount'] / total) * 100 : null]));
      },
      summary: (w, s, c) => {
        const t = s['totals'];
        return fields(w, {
          'Acquisition / Capital Cost (Capex)': money(c, t['capex']), 'Operational Cost (Opex)': money(c, t['opex']),
          ...Object.fromEntries(costOf(t).map(([name, v]) => [`• ${name}`, money(c, v)]))
        }, { title: `TCO Summary (${c.period})`, footer: { label: 'Total Cost of Ownership (TCO)', value: money(c, t['tco']) } });
      }
    }
  },
  'replacement-planning': {
    kpis: (s, c) => {
      const year = (i: number, prefix = '') => {
        const y = s['years'][i];
        return { label: prefix ? `${prefix} (${y['year']})` : y['year'], value: `${int(y['assets'])} Assets`, sub: money(c, y['cost']) };
      };
      return [{ value: int(s['assets']) }, { value: money(c, s['estimatedCost']) }, year(0, 'Next Year'), year(1), year(2), { value: unit(s['averageAge'], 'yrs', 'dec1') }, { value: pct(s['percentOfFleet']) }];
    },
    widgets: {
      trend: (w, s) => {
        const years: Summary[] = s['years'];
        const count = years.map((y) => y['assets']);
        return chart(w, years.map((y) => y['year']), [bars('Replacement Cost (INR)', years.map((y) => y['cost'] ?? 0)), line('Assets (Count)', count)], { rightMax: rightMax(count, 5) });
      },
      'Replacement Cost by Asset Category': byCategory('estimatedCost'),
      condition: (w, s) => {
        const of: Summary[] = s['byCondition'];
        const looks: Record<string, { label: string; color: string }> = {
          Poor: { label: 'Poor (Replace Now)', color: C.red }, Fair: { label: 'Fair (Plan Soon)', color: '#f5b700' }, Good: { label: 'Good (2–3 Years)', color: C.green }
        };
        const names = [...new Set(['Poor', 'Fair', 'Good', ...of.map((x) => x['condition'])])];
        return { ...w, rows: names.map((n) => ({ label: looks[n]?.label ?? n, color: looks[n]?.color ?? C.grey, pct: of.find((x) => x['condition'] === n)?.['percent'] ?? 0 })) } as Widget;
      },
      summary: (w, s) => {
        const years: Summary[] = s['years'];
        const sum = (key: string) => sumOf(years.map((y) => y[key]));
        return table(w, years.map((y) => [y['year'], y['assets'], y['cost'], y['approvedCapex'], y['variance']]), ['Total', sum('assets'), sum('cost'), sum('approvedCapex'), sum('variance')]);
      },
      insights: (w, s, c) => {
        const years: Summary[] = s['years'];
        const top = s['byCategory'][0];
        const share = top && s['estimatedCost'] ? ` (${(((top['amount'] ?? 0) / s['estimatedCost']) * 100).toFixed(1)}%)` : '';
        return {
          ...w,
          items: s['assets'] === 0 ? [{ title: 'No assets are due for replacement.' }] : [
            { title: `${int(s['assets'])} assets (${pct(s['percentOfFleet'])} of the fleet) are due for replacement.` },
            { title: `Total estimated replacement cost: ${money(c, s['estimatedCost'])} (${c.period}).` },
            { title: known(top?.['amount']) ? `Highest replacement spend: ${top['name']}${share}.` : 'No replacement cost is known yet.' },
            { title: `${int(years[0]['assets'])} assets (${money(c, years[0]['cost'])}) recommended for replacement in ${years[0]['year']}.` }
          ]
        } as Widget;
      }
    },
    options: () => ({ replacementYear: [0, 1, 2, 3, 4].map((n) => `FY ${new Date().getFullYear() + n}`) })
  },
  'budget-capex-planning': {
    kpis: (s, c) => [
      { label: `Total Budget (${s['year']})`, value: money(c, s['totalBudget']) }, { value: money(c, s['capex']) },
      { value: money(c, s['opex']), sub: s['annual'].some((a: Summary) => a['years'][0]['opexProjected']) ? 'Projected from the last 12 months' : undefined }, { value: money(c, s['committed']) },
      { value: pct(s['utilizationPercent']) }, { value: money(c, s['remaining'], 'gainloss') }
    ],
    widgets: {
      budgetActual: (w, s) => {
        const months: Summary[] = s['monthly'];
        const actual = bars('Actual (INR)', months.map((m) => m['actual'] ?? 0), LILAC);
        // Without any budget for this year there is nothing to compare with
        return chart(w, MONTHS_FY, months.some((m) => known(m['budget'])) ? [bars('Budget (INR)', months.map((m) => m['budget'] ?? 0)), actual] : [actual]);
      },
      allocation: (w, s, c) =>
        donut(w, [...topSlices(s['allocation']).map((x) => ({ ...x, name: `${x.name} (CAPEX)` })), slice('Operating Costs (OPEX)', s['opex'], C.lavender)], money(c, s['totalBudget'])),
      utilization: (w, s) => ({ ...w, rows: s['utilization'].filter((u: Summary) => known(u['percent'])).map((u: Summary) => ({ label: u['category'], pct: Math.round(u['percent']) })) }) as Widget,
      annual: (w, s) => {
        const list: Summary[] = s['annual'];
        const first = Number(String(s['year']).slice(-4));
        const years = [0, 1, 2].map((n) => `FY ${first + n}`);
        const columns: TableCol[] = [
          { label: 'Asset Category' },
          ...years.flatMap((y): TableCol[] => ['CAPEX', 'OPEX', 'Total'].map((t) => ({ label: `${t} (INR)`, type: 'money', group: `${y} (Plan)`, bold: t === 'Total' })))
        ];
        const values = (a: Summary): number[] => a['years'].flatMap((y: Summary) => [y['capex'], y['opex'], y['total']]);
        const total = Array.from({ length: 9 }, (_, i) => list.reduce((t, a) => t + values(a)[i], 0));
        return { ...table(w, list.map((a) => [a['category'], ...values(a)]), ['Total', ...total]), columns } as Widget;
      }
    },
    options: () => {
      const year = new Date().getFullYear();
      const quarters = (y: number) => [1, 2, 3, 4].map((q) => `Q${q} ${y}`);
      return { category: null, plannedDate: [...quarters(year), ...quarters(year + 1), ...quarters(year + 2), `FY ${year + 3}`] };
    }
  },
  'financial-reports': {
    kpis: (s, c) => {
      const t = s['totals'];
      return [
        { value: money(c, s['assetValue']) }, { value: money(c, t['opex']) }, { value: money(c, s['capexLast24Months']) }, { value: money(c, s['maintenanceWorkOrders']) }, { value: money(c, t['tco']) }, { value: pct(t['opexPercent']) }
      ];
    },
    widgets: {
      'Cost Breakdown (YTD)': (w, s, c) => {
        const t = s['totals'];
        return donut(w, [
          slice('Maintenance Cost', t['maintenance'], C.purple), slice('Spare Parts Cost', t['parts'], C.blue), slice('Labor Cost', t['labor'], C.green), slice('Energy Cost', t['energy'], C.orange),
          slice('Downtime Cost', t['downtime'], C.pink)
        ], money(c, t['opex']));
      },
      'Monthly Financial Trend': (w, s) => {
        const t = timeline(s['monthly'], ['total', 'opex']);
        return chart(w, t.labels, [bars('Total Cost (INR)', t.values[0]), line('Opex (INR)', t.values[1], C.blue, 'left')]);
      },
      'Top 5 Assets by Total Cost': (w, s) => table(w, s['topAssets'].map((a: Summary) => [a['assetId'], a['assetName'], a['category'], a['cost']]))
    }
  }
};

/** The energy used by the asset of a row; an asset with a second source has a row for it named "AC-1/Diesel". */
function usage(s: Summary, row: Row): Summary | undefined {
  return s['byAsset'].find((a: Summary) => a['energySource'] === row['energySource'] && (a['assetId'] === row['assetId'] || `${a['assetId']}/${a['energySource']}` === row['assetId']));
}

function dayOf(date: unknown): CellValue {
  const m = /^(\d{4}-\d{2})-(\d{2})/.exec(String(date ?? ''));
  return m ? `${m[2]} ${monthText(m[1])}` : null;
}
