import { finDate } from 'shared-ui';
import { ChartSeries, ChartSlice, RA_SERIES_COLORS } from './charts';
import { formatCell, inr, toNumber } from './fin-format';
import { CellValue, KvField, Row, Widget } from './fin.models';

/**
 * Api builds: the charts, breakdown tables and detail panels of the Financial pages drawn from the screen's
 * `summary` (GET /api/financial/{slug}) and the selected row, in place of figures worked out from the sample ledger.
 * Where the service has no figure for a value the panel shows '-' or stays empty; nothing is made up.
 */
export interface LiveContext {
  slug: string;
  summary: Record<string, unknown> | null;
  currency: string;
  /** The service's label of the period shown ("2026-01-01 to 2026-12-31", "All time" …) */
  periodLabel: string;
  /** The selected register row */
  row: Row | null;
}

type Sum = Record<string, unknown>;
interface Named {
  name: string;
  amount: number | null;
  count?: number;
}

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const arr = <T>(v: unknown): T[] => (Array.isArray(v) ? (v as T[]) : []);
const num = (v: unknown): number => (typeof v === 'number' && Number.isFinite(v) ? v : 0);
const numOrNull = (v: unknown): number | null => (typeof v === 'number' && Number.isFinite(v) ? v : null);
const pct1 = (a: number, b: number) => (b ? Math.round((a / b) * 1000) / 10 : 0);
const has = (v: unknown) => v !== null && v !== undefined && v !== '';

/** "2026-03" → "Mar 26" */
export function monthLabel(ym: string): string {
  const [y, m] = String(ym).split('-');
  return m ? `${MON[Number(m) - 1] ?? m} ${y.slice(2)}` : String(ym);
}

/** Same series (names, colours, axes), new labels and values */
function combo(w: Extract<Widget, { type: 'combo' }>, labels: string[], values: number[][]): Widget {
  const series: ChartSeries[] = w.series.map((s, i) => ({ ...s, values: values[i] ?? labels.map(() => 0) }));
  // A right-hand count axis was sized for the sample figures
  const right = w.series.findIndex((s) => s.axis === 'right' || s.type === 'line');
  const rightMax = w.rightPercent ? w.rightMax : right >= 0 && w.rightMax !== undefined ? Math.max(5, Math.ceil(Math.max(0, ...(values[right] ?? [])) * 1.3)) : w.rightMax;
  return { ...w, labels, series, rightMax };
}

/** Slices named as the service names them; colours of a same-named sample slice are kept */
function donut(w: Extract<Widget, { type: 'donut' }>, items: { name: string; value: number }[], center: string): Widget {
  const slices: ChartSlice[] = items
    .filter((x) => x.value > 0)
    .map((x, i) => ({ name: x.name, value: x.value, color: w.slices.find((s) => s.name === x.name)?.color ?? w.slices[i]?.color ?? RA_SERIES_COLORS[i % RA_SERIES_COLORS.length] }));
  return { ...w, slices, center };
}

/** A kv panel with some fields replaced (by label) */
function kv(w: Extract<Widget, { type: 'kv' }>, patch: Record<string, Partial<KvField> | null>): Widget {
  return {
    ...w,
    fields: w.fields.map((f) => (f.label in patch ? (patch[f.label] === null ? { ...f, value: '-' } : { ...f, ...patch[f.label] }) : f))
  };
}

export function fillLiveWidget(w: Widget, ctx: LiveContext): Widget {
  if (w.type === 'pair') return { ...w, items: w.items.map((x) => fillLiveWidget(x, ctx)) };
  const s: Sum = ctx.summary ?? {};
  const cur = ctx.currency || 'INR';
  const money = (v: unknown) => (numOrNull(v) === null ? '-' : cur === 'INR' ? inr(Math.round(num(v))) : `${cur} ${formatCell(Math.round(num(v)), 'money')}`);
  const r = ctx.row;
  const title = 'title' in w ? w.title : '';
  const id = w.id ?? '';
  const totals = (s['totals'] ?? {}) as Sum;
  const byNamed = (k: string) => arr<Named>(s[k]).map((x) => ({ name: x.name, value: num(x.amount) }));

  switch (ctx.slug) {
    // ----- Books: accumulated depreciation, net book value
    case 'accumulated-depreciation':
    case 'net-book-value': {
      const years = arr<{ label: string; cost: number; accumulated: number; netBookValue: number }>(s['years']);
      const cats = arr<{ category: string; cost: number; accumulated: number; netBookValue: number; percentDepreciated: number | null }>(s['categories']);
      if (w.type === 'combo' && id === 'trend') {
        const nbv = ctx.slug === 'net-book-value';
        return combo(w, years.map((y) => y.label), [
          years.map((y) => (nbv ? y.netBookValue : y.accumulated)),
          years.map((y) => pct1(nbv ? y.netBookValue : y.accumulated, y.cost))
        ]);
      }
      if (w.type === 'table' && (id === 'summary' || id === 'byCategory')) {
        const nbv = id === 'byCategory';
        return {
          ...w,
          rows: cats.map((c) => [c.category, c.cost, c.accumulated, c.netBookValue, nbv ? pct1(c.netBookValue, c.cost) : (c.percentDepreciated ?? pct1(c.accumulated, c.cost))]),
          total: cats.length ? ['Total', num(s['cost']), num(s['accumulatedDepreciation']), num(s['netBookValue']), num(nbv ? s['netBookValuePercent'] : s['percentDepreciated'])] : undefined
        };
      }
      if (w.type === 'table' && title.startsWith('Accumulated Depreciation Rollforward')) {
        // Opening = last year's closing; the change over the year stands for its charge (the first year has no opening)
        return {
          ...w,
          rows: years.map((y, i) => [y.label, i ? years[i - 1].accumulated : null, i ? y.accumulated - years[i - 1].accumulated : null, y.accumulated])
        };
      }
      if (w.type === 'kv' && title.startsWith('Asset NBV Details')) {
        return kv(w, { 'As of Date': { value: typeof s['asOf'] === 'string' ? finDate(String(s['asOf']).slice(0, 10)) : '-' } });
      }
      return w;
    }

    case 'depreciation-method':
      if (w.type === 'kv' && id === 'details' && r) return kv(w, { 'Residual Value (%)': has(r['residual']) ? { value: `${toNumber(r['residual']).toFixed(2)} %` } : null });
      return w;

    // ----- Acquisition, installation, capitalization: the row's own breakdown
    case 'acquisition-cost': {
      if (!r) return w;
      if (w.type === 'kv' && id === 'details') {
        const rate = numOrNull(r['exchangeRate']);
        return kv(w, { Currency: { value: (r['purchaseCurrency'] as string) || cur }, 'Exchange Rate': rate === null ? null : { value: rate.toFixed(4) } });
      }
      if (w.type === 'table' && id === 'breakdown') {
        const parts: [string, string][] = [
          ['Base Purchase Price', 'basePrice'], ['Delivery & Transportation', 'deliveryCost'],
          ['Installation & Commissioning', 'commissioningCost'], ['Other Charges (Testing, Training)', 'otherCharges']
        ];
        return { ...w, title: `Cost Breakdown (${cur})`, rows: parts.filter(([, k]) => has(r[k])).map(([label, k]) => [label, toNumber(r[k])]) };
      }
      if (w.type === 'kv' && title === 'Capitalization') {
        const life = numOrNull(r['usefulLife']);
        const residual = numOrNull(r['residualValue']);
        const rp = numOrNull(r['residualPercent']);
        return kv(w, {
          'Asset Life': life === null ? null : { value: `${formatCell(life, 'dec1')} Years` },
          'Depreciation Method': has(r['method']) ? { value: r['method'] } : null,
          'Residual Value': residual === null ? null : { value: `${money(residual)}${rp === null ? '' : ` (${formatCell(rp, 'dec1')}%)`}` }
        });
      }
      if (w.type === 'list' && title.startsWith('Attached Documents')) {
        const docs = arr<{ name: string; url: string }>((r as Record<string, unknown>)['documents']);
        return { ...w, title: `Attached Documents (${docs.length})`, items: docs.map((d) => ({ title: d.name, url: d.url })) };
      }
      return w;
    }

    case 'installation-cost': {
      if (!r || w.type !== 'table' || !title.startsWith('Cost Breakdown')) return w;
      const parts: [string, string][] = [
        ['Site Preparation', 'sitePreparation'], ['Installation (Labor)', 'laborComponent'], ['Commissioning & Testing', 'testing'], ['Misc. (Consumables, Travel, etc.)', 'misc']
      ];
      return { ...w, title: `Cost Breakdown (${cur})`, rows: parts.filter(([, k]) => has(r[k])).map(([label, k]) => [label, toNumber(r[k])]) };
    }

    case 'capitalization': {
      if (!r || w.type !== 'kv') return w;
      const life = numOrNull(r['usefulLife']);
      if (title === 'Capitalization Details') return kv(w, { 'Useful Life': life === null ? null : { value: `${formatCell(life, 'dec1')} Years` } });
      if (id === 'accounting') {
        return kv(w, {
          'GL Account': has(r['glAccount']) ? { value: r['glAccount'] } : null,
          // The service has no capitalization method
          'Capitalization Method': null,
          'Asset Class': has(r['assetClass']) ? { value: r['assetClass'] } : null,
          'Book Value (as of today)': { value: money(r['bookValue']) }
        });
      }
      if (id === 'link') {
        const method = has(r['method']) ? String(r['method']) : '';
        return kv(w, { 'Depreciation Profile': method || life !== null ? { value: [method, life !== null ? `${formatCell(life, 'dec1')} Years` : ''].filter(Boolean).join(' – ') } : null });
      }
      return w;
    }

    // ----- Running costs
    case 'maintenance-cost': {
      const monthly = arr<Named>(s['monthly']);
      if (w.type === 'donut' && id === 'byType') return donut(w, byNamed('byType'), money(s['totalCost']));
      if (w.type === 'combo' && id === 'trend') {
        const value = num(s['assetValue']);
        return combo(w, monthly.map((m) => monthLabel(m.name)), [monthly.map((m) => num(m.amount)), monthly.map((m) => (value ? Math.round(((num(m.amount) * 12) / value) * 1000) / 10 : 0))]);
      }
      if (w.type === 'table' && id === 'top') {
        return { ...w, rows: arr<{ assetName: string; category: string; cost: number }>(s['topAssets']).map((a) => [a.assetName, a.category, num(a.cost)]) };
      }
      return w;
    }

    case 'spare-parts-costs': {
      if (w.type === 'combo' && title === 'Spare Parts Cost Trend') {
        const m = arr<{ month: string; cost: number; quantity: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.quantity))]);
      }
      if (w.type === 'donut' && title === 'Spare Parts Cost by Category') {
        const items = byNamed('byCategory');
        return donut(w, items, money(items.reduce((a, x) => a + x.value, 0)));
      }
      if (w.type === 'table' && id === 'recent') {
        const recent = arr<{ date: string | null; workOrder: string | null; asset: string | null; part: string | null; quantity: number | null; cost: number | null }>(s['recent']);
        return { ...w, rows: recent.map((u) => [u.date ? finDate(u.date.slice(0, 10)) : '', u.workOrder, u.asset, u.part, u.quantity, u.cost] as CellValue[]) };
      }
      return w;
    }

    case 'labor-cost': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<{ month: string; cost: number; hours: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.hours))]);
      }
      if (w.type === 'donut' && id === 'byType') {
        return donut(w, [{ name: 'Internal Labor', value: num(s['internal']) }, { name: 'External Labor', value: num(s['external']) }], money(s['totalCost']));
      }
      if (w.type === 'table' && id === 'breakdown') {
        const b = arr<{ type: string; hours: number; averageRate: number | null; cost: number; percent: number | null }>(s['breakdown']);
        return {
          ...w,
          rows: b.map((x) => [x.type, Math.round(num(x.hours)), x.averageRate, num(x.cost), x.percent]),
          total: b.length ? ['Total', Math.round(num(s['hours'])), numOrNull(s['averageRate']), num(s['totalCost']), 100] : undefined
        };
      }
      return w;
    }

    case 'energy-cost': {
      const byAsset = arr<{ assetId: string; energySource: string | null; unit: string; months: { month: string; consumption: number; cost: number | null }[] }>(s['byAsset']);
      const mine = r ? byAsset.filter((a) => a.assetId === r['assetId']) : [];
      const own = mine.find((a) => a.energySource === r?.['energySource']) ?? mine[0];
      if (w.type === 'combo' && title === 'Energy Cost Trend') {
        const m = arr<{ month: string; cost: number; consumption: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.consumption))]);
      }
      if (w.type === 'donut' && title === 'Energy Cost by Asset Category') return donut(w, byNamed('byCategory'), money(s['totalCost']));
      if (w.type === 'kv' && id === 'details' && r) {
        const last = own?.months.at(-1);
        return {
          ...w,
          fields: w.fields.map((f) =>
            f.label.endsWith(' Consumption') && !f.label.startsWith('This Year')
              ? last
                ? { ...f, label: `${monthLabel(last.month)} Consumption`, value: `${formatCell(Math.round(last.consumption), 'int')} ${own!.unit}` }
                : { ...f, label: 'Last Month Consumption', value: '-' }
              : f
          )
        };
      }
      if (w.type === 'table' && id === 'monthly') {
        return {
          ...w,
          rows: (own?.months ?? []).map((m) => [monthLabel(m.month), m.consumption, m.consumption && m.cost !== null ? Math.round((m.cost / m.consumption) * 100) / 100 : null, m.cost])
        };
      }
      return w;
    }

    case 'downtime-cost': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<{ month: string; cost: number; hours: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.hours))]);
      }
      if (w.type === 'donut' && id === 'byCause') return donut(w, byNamed('byCause'), money(s['totalCost']));
      if (w.type === 'table' && id === 'summary') {
        const c = arr<{ category: string; events: number; hours: number; cost: number | null; averageCostPerHour: number | null; percent: number | null }>(s['byCategory']);
        return {
          ...w,
          rows: c.map((x) => [x.category, x.events, Math.round(num(x.hours) * 10) / 10, x.averageCostPerHour, x.cost, x.percent]),
          total: c.length ? ['Total', num(s['events']), Math.round(num(s['hours']) * 10) / 10, numOrNull(s['averageCostPerHour']), numOrNull(s['totalCost']), 100] : undefined
        };
      }
      return w;
    }

    case 'disposal-value': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<Named>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.name)), [m.map((x) => num(x.amount)), m.map((x) => num(x.count))]);
      }
      if (w.type === 'donut' && id === 'byCategory') return donut(w, byNamed('byCategory'), money(s['totalValue']));
      if (w.type === 'table' && id === 'summary') {
        const t = arr<{ type: string; assets: number; bookValue: number | null; disposalValue: number | null; gainLoss: number | null }>(s['byType']);
        return {
          ...w,
          rows: t.map((x) => [x.type, x.assets, x.bookValue, x.disposalValue, x.gainLoss]),
          total: t.length ? ['Total', num(s['assetsDisposed']), numOrNull(s['totalBookValue']), numOrNull(s['totalValue']), num(s['gain']) - num(s['loss'])] : undefined
        };
      }
      return w;
    }

    // ----- TCO and the reports dashboard
    case 'total-cost-of-ownership':
    case 'financial-reports': {
      const monthly = arr<{ month: string; total: number; opex: number }>(s['monthly']);
      const labels = monthly.map((m) => monthLabel(m.month));
      if (w.type === 'donut' && (id === 'breakdown' || title.startsWith('Cost Breakdown'))) {
        const opexOnly = ctx.slug === 'financial-reports';
        const items = [
          ...(opexOnly ? [] : [{ name: 'Acquisition (Capex)', value: num(totals['capex']) }]),
          { name: opexOnly ? 'Maintenance Cost' : 'Maintenance Cost', value: num(totals['maintenance']) },
          { name: opexOnly ? 'Spare Parts Cost' : 'Spare Parts', value: num(totals['parts']) },
          { name: 'Labor Cost', value: num(totals['labor']) },
          { name: 'Energy Cost', value: num(totals['energy']) },
          { name: 'Downtime Cost', value: num(totals['downtime']) }
        ];
        return { ...donut(w, items, money(opexOnly ? totals['opex'] : totals['tco'])), ...(opexOnly ? { title: `Cost Breakdown (${ctx.periodLabel || 'Period'})` } : {}) } as Widget;
      }
      if (w.type === 'combo' && (id === 'trend' || title === 'Monthly Financial Trend')) {
        if (ctx.slug === 'financial-reports') return combo(w, labels, [monthly.map((m) => num(m.total)), monthly.map((m) => num(m.opex))]);
        let run = 0;
        return combo(w, labels, [monthly.map((m) => num(m.total)), monthly.map((m) => (run += num(m.total)))]);
      }
      if (w.type === 'table' && id === 'byCategory') {
        const c = byNamed('byCategory');
        const all = c.reduce((a, x) => a + x.value, 0);
        return { ...w, rows: c.map((x) => [x.name, x.value, pct1(x.value, all)]) };
      }
      if (w.type === 'table' && title === 'Top 5 Assets by Total Cost') {
        return { ...w, rows: arr<{ assetId: string; assetName: string | null; category: string | null; cost: number | null }>(s['topAssets']).map((a) => [a.assetId, a.assetName, a.category, a.cost]) };
      }
      if (w.type === 'kv' && id === 'summary') {
        return {
          ...w,
          title: `TCO Summary (${ctx.periodLabel || 'Period'})`,
          fields: [
            { label: 'Acquisition / Capital Cost (Capex)', value: money(totals['capex']) },
            { label: 'Operational Cost (Opex)', value: money(totals['opex']) },
            { label: '• Maintenance', value: money(totals['maintenance']) },
            { label: '• Energy', value: money(totals['energy']) },
            { label: '• Labor', value: money(totals['labor']) },
            { label: '• Spare Parts', value: money(totals['parts']) },
            { label: '• Downtime', value: money(totals['downtime']) }
          ],
          footer: { label: 'Total Cost of Ownership (TCO)', value: money(totals['tco']) }
        };
      }
      return w;
    }

    // ----- Planning
    case 'replacement-planning': {
      const years = arr<{ year: string; assets: number; cost: number | null; approvedCapex: number | null; variance: number | null }>(s['years']);
      if (w.type === 'combo' && id === 'trend') return combo(w, years.map((y) => y.year), [years.map((y) => num(y.cost)), years.map((y) => y.assets)]);
      if (w.type === 'donut' && title === 'Replacement Cost by Asset Category') return donut(w, byNamed('byCategory'), money(s['estimatedCost']));
      if (w.type === 'hbars' && id === 'condition') {
        const conds = arr<{ condition: string; assets: number; percent: number | null }>(s['byCondition']);
        return {
          ...w,
          rows: conds.map((c) => {
            const sample = w.rows.find((x) => x.label.startsWith(c.condition));
            return { label: sample?.label ?? c.condition, pct: num(c.percent), color: sample?.color };
          })
        };
      }
      if (w.type === 'table' && id === 'summary') {
        const sum = (k: 'assets' | 'cost' | 'approvedCapex' | 'variance') => years.reduce((a, y) => a + num(y[k]), 0);
        return {
          ...w,
          rows: years.map((y) => [y.year, y.assets, y.cost, y.approvedCapex, y.variance]),
          total: years.length ? ['Total', sum('assets'), sum('cost'), sum('approvedCapex'), sum('variance')] : undefined
        };
      }
      if (w.type === 'list' && id === 'insights') {
        const cats = byNamed('byCategory');
        const est = num(s['estimatedCost']);
        const items: { title: string }[] = [
          { title: `${num(s['assets'])} assets (${num(s['percentOfFleet']).toFixed(1)}% of the fleet) are due for replacement.` },
          { title: `Total estimated replacement cost: ${money(s['estimatedCost'])}.` }
        ];
        if (cats[0]) items.push({ title: `Highest replacement spend: ${cats[0].name} (${pct1(cats[0].value, est).toFixed(1)}%).` });
        if (years[0]) items.push({ title: `${years[0].assets} assets (${money(years[0].cost)}) recommended for replacement in ${years[0].year}.` });
        return { ...w, items };
      }
      return w;
    }

    case 'budget-capex-planning': {
      if (w.type === 'combo' && id === 'budgetActual') {
        const m = arr<{ month: string; budget: number | null; actual: number | null }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.budget)), m.map((x) => num(x.actual))]);
      }
      if (w.type === 'donut' && id === 'allocation') {
        return donut(w, [...byNamed('allocation').map((x) => ({ name: `${x.name} (CAPEX)`, value: x.value })), { name: 'OPEX', value: num(s['opex']) }], money(s['totalBudget']));
      }
      if (w.type === 'hbars' && id === 'utilization') {
        return { ...w, rows: arr<{ category: string; percent: number | null }>(s['utilization']).map((u, i) => ({ label: u.category, pct: num(u.percent), color: w.rows[i]?.color })) };
      }
      if (w.type === 'table' && id === 'annual') {
        const annual = arr<{ category: string; years: { year: string; capex: number; opex: number; total: number }[] }>(s['annual']);
        const fys = annual[0]?.years.map((y) => y.year) ?? [];
        const columns = fys.length
          ? [w.columns[0], ...fys.flatMap((fy, i) => w.columns.slice(1 + i * 3, 4 + i * 3).map((c) => ({ ...c, group: `${fy} (Plan)` })))]
          : w.columns;
        const rows = annual.map((a) => [a.category, ...a.years.flatMap((y) => [y.capex, y.opex, y.total])] as CellValue[]);
        const total = rows.length ? ['Total', ...Array.from({ length: columns.length - 1 }, (_, i) => rows.reduce((t, x) => t + toNumber(x[i + 1]), 0))] : undefined;
        return { ...w, columns, rows, total };
      }
      return w;
    }

    // ----- Registers with no sample page (api builds only)
    case 'opex-budgets': {
      if (w.type === 'combo' && id === 'monthly') {
        const m = arr<{ month: string; budget: number | null; actual: number | null }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.budget)), m.map((x) => num(x.actual))]);
      }
      if (w.type === 'table' && id === 'annual') {
        // OPEX of each category for the planned years; "(projected)" where a year has no budget and is grown from last year's spend
        const annual = arr<{ category: string; years: { year: string; opex: number; opexProjected: boolean }[] }>(s['annual']);
        const fys = annual[0]?.years.map((y) => y.year) ?? [];
        const columns = [w.columns[0], ...fys.map((fy) => ({ label: `${fy} OPEX`, type: 'money' as const }))];
        const rows = annual.map((a) => [a.category, ...a.years.map((y) => (y.opexProjected ? `${formatCell(Math.round(num(y.opex)), 'money')} (projected)` : num(y.opex)))] as CellValue[]);
        const total = rows.length ? ['Total', ...fys.map((_, i) => annual.reduce((t, a) => t + num(a.years[i]?.opex), 0))] : undefined;
        return { ...w, columns, rows, total };
      }
      return w;
    }

    case 'revaluation': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<Named>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.name)), [m.map((x) => num(x.amount)), m.map((x) => num(x.count))]);
      }
      if (w.type === 'donut' && id === 'byStatus') {
        const items = [
          { name: 'Approved', value: num(s['approved']) }, { name: 'Waiting', value: num(s['waiting']) }, { name: 'Rejected', value: num(s['rejected']) }
        ];
        return donut(w, items, formatCell(num(s['revaluations']), 'int'));
      }
      if (w.type === 'table' && (id === 'byCategory' || id === 'byMethod')) {
        const list = arr<Named>(s[id]);
        return { ...w, rows: list.map((x) => [x.name, num(x.count), numOrNull(x.amount)]), total: list.length ? ['Total', list.reduce((t, x) => t + num(x.count), 0), num(s['netChange'])] : undefined };
      }
      return w;
    }

    case 'impairment': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<Named>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.name)), [m.map((x) => num(x.amount)), m.map((x) => num(x.count))]);
      }
      if (w.type === 'donut' && id === 'byIndicator') return donut(w, byNamed('byIndicator'), money(s['impairmentLoss']));
      if (w.type === 'table' && id === 'byCategory') {
        const list = arr<Named>(s['byCategory']);
        return { ...w, rows: list.map((x) => [x.name, num(x.count), numOrNull(x.amount)]), total: list.length ? ['Total', list.reduce((t, x) => t + num(x.count), 0), num(s['impairmentLoss'])] : undefined };
      }
      return w;
    }

    case 'disposal-gain-loss': {
      if (w.type === 'combo' && id === 'trend') {
        const m = arr<Named>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.name)), [m.map((x) => num(x.amount)), m.map((x) => num(x.count))]);
      }
      if (w.type === 'donut' && id === 'byResult') {
        const items = [
          { name: 'Gain', value: num(s['assetsWithGain']) }, { name: 'Loss', value: num(s['assetsWithLoss']) }, { name: 'No disposal value', value: num(s['withoutValue']) }
        ];
        return donut(w, items, formatCell(num(s['assetsDisposed']), 'int'));
      }
      if (w.type === 'table' && (id === 'byType' || id === 'byCategory')) {
        const list = arr<Named>(s[id]);
        return { ...w, rows: list.map((x) => [x.name, num(x.count), numOrNull(x.amount)]), total: list.length ? ['Total', list.reduce((t, x) => t + num(x.count), 0), numOrNull(s['netGainLoss'])] : undefined };
      }
      return w;
    }

    case 'part-consumptions': {
      if (w.type === 'combo' && id === 'monthly') {
        const m = arr<{ month: string; cost: number; quantity: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.quantity))]);
      }
      if (w.type === 'donut' && id === 'byCategory') return donut(w, byNamed('byCategory'), money(s['consumed']));
      return w;
    }

    case 'energy-readings': {
      if (w.type === 'combo' && id === 'monthly') {
        const m = arr<{ month: string; cost: number; consumption: number }>(s['monthly']);
        return combo(w, m.map((x) => monthLabel(x.month)), [m.map((x) => num(x.cost)), m.map((x) => num(x.consumption))]);
      }
      if (w.type === 'donut' && id === 'byCategory') return donut(w, byNamed('byCategory'), money(s['totalCost']));
      return w;
    }
  }
  return w;
}
