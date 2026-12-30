import { ScreenDto } from './fin-api.service';
import { monthLabels, periodChoices, showDay } from './fin-dates';
import { liveColumns, liveConfig, relabel, toRow } from './live-config';
import { LIVE_SPECS, LiveContext, timeline } from './live-specs';
import { FinPageConfig, Row, Widget } from '../shared/fin.models';

const context = (over: Partial<LiveContext> = {}): LiveContext => ({ currency: 'INR', period: 'This Year', documents: () => [], schedule: () => undefined, ...over });
const screen = (summary: object): ScreenDto => ({ slug: '', currency: 'INR', total: 0, pageSize: 0, rows: [], fields: [], refusals: { add: null, edit: null, remove: null }, summary, unconverted: [] });
const page = (slug: string, summary: object | null, rows: Row[] = [], c = context()): FinPageConfig =>
  liveConfig({ slug, choices: periodChoices(slug), screen: summary && screen(summary), rows, context: c });
const widgets = (p: FinPageConfig, row: Row | null = null): Widget[] =>
  p.layout.flatMap((r) => r.cells.flat()).map((w) => (typeof w === 'function' ? w(row, p.register?.rows ?? []) : w)).filter((w): w is Widget => !!w).flatMap((w) => (w.type === 'pair' ? w.items : [w]));

describe('Live financial pages', () => {
  it('show no figure at all while nothing is known', () => {
    for (const slug of Object.keys(LIVE_SPECS)) {
      const p = page(slug, null);
      expect(p.kpis.every((k) => k.value === '-')).withContext(slug).toBeTrue();
      expect(p.kpis.length).withContext(slug).toBeGreaterThan(5);
      expect(JSON.stringify(widgets(p))).withContext(slug).not.toMatch(/undefined|NaN|INR \d/);
    }
  });

  it('show an unknown amount as "-" and never as 0', () => {
    const month = { month: '2026-01', cost: 0, hours: 2 };
    const p = page('downtime-cost', { totalCost: null, hours: 2, events: 1, averageCostPerHour: null, availabilityPercent: null, averageHoursPerEvent: 2, eventsWithoutCost: 1, byCause: [], byCategory: [], monthly: [month] });
    expect(p.kpis.map((k) => k.value)).toEqual(['-', '2.0 hrs', '1', '-', '-', '2.0 hrs']);
    const chart = widgets(p).find((w) => w.type === 'combo')!;
    expect(chart.type === 'combo' && chart.series.map((s) => s.name)).toEqual(['Downtime (hrs)']);
  });

  it('take the cost breakdown of a purchase from the record', () => {
    const summary = { assets: 1, totalCost: 100, last24Months: 100, averageCost: 100, capexLast24Months: 0, nonCapexLast24Months: 100 };
    const row: Row = { assetId: 'A1', assetName: 'Fan', status: 'Pending', cost: 100, basePrice: 90, deliveryCost: 10, purchaseCurrency: 'USD', exchangeRate: 83.5 };
    const all = widgets(page('acquisition-cost', summary, [row], context({ documents: () => [{ name: 'invoice.pdf', url: '/media/1' }] })), row);
    const table = all.find((w) => w.id === 'breakdown')!;
    expect(table.type === 'table' && table.rows.map((r) => r[1])).toEqual([90, 10, null, null]);
    const details = all.find((w) => w.id === 'details')!;
    expect(details.type === 'kv' && details.fields.find((f) => f.label === 'Exchange Rate')?.value).toBe('83.5000');
    const docs = all.find((w) => w.type === 'list')!;
    expect(docs.type === 'list' && [docs.title, docs.items[0].title]).toEqual(['Attached Documents (1)', 'invoice.pdf']);
  });

  it('total only the increases in the revaluation ring', () => {
    const ring = widgets(page('revaluation', { byCategory: [{ name: 'HVAC', amount: 38531 }, { name: 'Pumps', amount: -500 }], monthly: [] })).find((w) => w.type === 'donut')!;
    expect(ring.type === 'donut' && [ring.title, ring.center, ring.slices.length]).toEqual(['Increase by Category', 'INR 38,531', 1]);
  });

  it('name the currency and the period on show, but leave record data alone', () => {
    const t = relabel('AED', 'Last Year', 'labor-cost');
    expect([t('Labor Rate (INR/hr)'), t('INR 1,200'), t('Total Opex (YTD)'), t('INR Motors')]).toEqual(['Labor Rate (AED/hr)', 'AED 1,200', 'Total Opex (Last Year)', 'INR Motors']);
    expect(relabel('INR', 'This Year', 'labor-cost')('Total Opex (YTD)')).toBe('Total Opex (YTD)');
  });

  it('turn the days of the service into the text of the screens and keep only plain values', () => {
    const row = toRow({ key: 'WO-1', date: '2026-11-10', cost: 5, vendor: null, adjustedFields: ['cost'], sourceChanged: false }, liveColumns('maintenance-cost'));
    expect(row).toEqual({ key: 'WO-1', date: '10 Nov 2026', cost: 5, vendor: null });
    expect(showDay('soon')).toBeNull();
  });
});

describe('Periods', () => {
  it('ask for whole quarters and years, also in January', () => {
    const [year, quarter, last] = periodChoices('labor-cost', new Date(2027, 0, 15));
    expect(year.query).toEqual({ from: '2027-01-01', to: '2027-01-15' });
    expect(quarter.query).toEqual({ from: '2026-10-01', to: '2026-12-31' });
    expect(last.query).toEqual({ from: '2026-01-01', to: '2026-12-31' });
    expect(periodChoices('net-book-value', new Date(2027, 0, 31)).map((c) => c.option)).toEqual(['31 Jan 2027', '31 Dec 2026', '30 Nov 2026']);
    expect(periodChoices('disposal-value')[0].query).toEqual({ period: 'all' });
    expect(periodChoices('replacement-planning', new Date(2026, 5, 1))[1].query).toEqual({ year: 2027 });
  });

  it('draw years instead of months when there are many', () => {
    const months = Array.from({ length: 30 }, (_, i) => ({ month: `${2024 + Math.floor(i / 12)}-${String((i % 12) + 1).padStart(2, '0')}`, cost: 1 }));
    expect(timeline(months, ['cost'])).toEqual({ labels: ['2024', '2025', '2026'], values: [[12, 12, 6]] });
    expect(monthLabels(['2025-12', '2026-01'])).toEqual(['Dec\n2025', 'Jan\n2026']);
  });
});
