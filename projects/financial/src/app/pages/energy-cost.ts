import { Box, ChartColumn, ChartPie, Coins, FileText, Gauge, Leaf, List, MapPin, Snowflake, TrendingDown, Zap, CalendarDays } from 'lucide-angular';
import { FIN_YEAR, FinLedger } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { inr, formatCell, toNumber } from '../shared/fin-format';
import { ASSET_STATUS, C, CATEGORIES, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

function compute(row: Row): Row {
  return { ...row, energyCost: Math.round(toNumber(row['consumption']) * toNumber(row['unitCost'])) };
}

const unit = (r: Row) => (r['energySource'] === 'Diesel' ? 'L' : 'kWh');

export const ENERGY_COST = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const monthlyOf = new Map(l.energy.map((e) => [e.tag, e.monthly]));
  const kwh = t.energyUnits;
  const co2 = (l.energy.reduce((a, e) => a + (e.unit === 'kWh' ? e.consumption * 0.82 : e.consumption * 2.68), 0)) / 1000;
  const weightedChange = t.energy ? l.energy.reduce((a, e) => a + e.vsLastYear * e.consumption * e.unitCost, 0) / t.energy : 0;
  const byCategory = new Map<string, number>();
  for (const e of l.energy) byCategory.set(e.category, (byCategory.get(e.category) ?? 0) + e.consumption * e.unitCost);
  const palette = [C.purple, C.blue, C.green, C.orange, C.pink, C.grey];
  const slices = [...byCategory.entries()].sort((a, b) => b[1] - a[1]).map(([name, value], i) => ({ name, value: Math.round(value), color: palette[i % palette.length] }));
  const lastMonth = MONTHS_YTD[MONTHS_YTD.length - 1];
  return {
  slug: 'energy-cost',
  title: 'Energy Cost',
  subtitle: 'Track and analyze energy consumption and cost of assets (e.g., equipment, HVAC, chillers, compressors, etc.).',
  icon: Zap,
  period: PERIOD_YTD,
  addLabel: 'Add Reading',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Energy Cost', value: inr(t.energy), icon: Coins, tone: 'purple' },
    { label: 'Total Consumption', value: `${formatCell(Math.round(kwh), 'int')} kWh`, icon: Zap, tone: 'green' },
    { label: 'Avg. Unit Cost', value: `INR ${kwh ? (l.energy.filter((e) => e.unit === 'kWh').reduce((a, e) => a + e.consumption * e.unitCost, 0) / kwh).toFixed(2) : '0.00'} /kWh`, icon: Gauge, tone: 'purple' },
    { label: 'CO₂ Emission (Est.)', value: `${formatCell(Math.round(co2), 'int')} tCO₂e`, icon: Leaf, tone: 'green' },
    { label: '% of Total Opex', value: `${t.opex ? ((t.energy / t.opex) * 100).toFixed(1) : '0.0'}%`, icon: ChartColumn, tone: 'purple', valueTone: 'good' },
    { label: 'vs. Last Year', value: `${weightedChange > 0 ? '+' : ''}${weightedChange.toFixed(1)}%`, icon: TrendingDown, tone: weightedChange <= 0 ? 'green' : 'red', valueTone: weightedChange <= 0 ? 'good' : 'bad' }
  ],
  tabs: [
    { label: 'Energy Cost Register', icon: List, view: { kind: 'main' } },
    { label: 'Consumption by Asset', icon: ChartColumn, view: { kind: 'group', by: 'assetName' } },
    { label: 'Cost by Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'Cost by Location', icon: MapPin, view: { kind: 'group', by: 'location' } },
    { label: 'Meter Readings', icon: CalendarDays, view: { kind: 'widgets', ids: ['details', 'monthly'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'energySource', label: 'Energy Source', options: ['Electricity', 'Diesel', 'Natural Gas', 'Solar'] },
      { key: 'consumption', label: 'Consumption (kWh / L)', type: 'int', required: true },
      { key: 'unitCost', label: 'Unit Cost (INR/unit)', type: 'rate', required: true },
      { key: 'energyCost', label: 'Energy Cost (INR)', type: 'money', bold: true, computed: true },
      { key: 'vsLastYear', label: 'vs. Last Year', type: 'change' },
      { key: 'status', label: 'Status', status: true, options: ASSET_STATUS },
      { key: 'location', label: 'Location', hidden: true },
      { key: 'meterId', label: 'Meter ID', hidden: true }
    ],
    rows: l.energy.map((e) => ({
      assetId: e.tag, assetName: e.name, category: e.category, energySource: e.source, consumption: e.consumption, unitCost: e.unitCost,
      energyCost: Math.round(e.consumption * e.unitCost), vsLastYear: e.vsLastYear, status: e.status, location: e.location, meterId: e.meterId
    })),
    idKey: 'assetId',
    searchKeys: ['assetId', 'assetName', 'meterId'],
    searchPlaceholder: 'Search by asset ID, asset name...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'location', label: 'Location' }, { key: 'energySource', label: 'Energy Source' }],
    compute,
    defaults: () => ({ category: 'HVAC', energySource: 'Electricity', unitCost: 8.5, status: 'In Use', vsLastYear: 0 }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'energyCost', figureLabel: 'Energy Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            type: 'combo', title: 'Energy Cost Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)',
            series: [
              bars('Energy Cost (INR)', l.monthly.energy),
              line('Consumption (kWh)', l.monthly.energyUnits)
            ],
            rightMax: Math.max(1000, Math.ceil(Math.max(...l.monthly.energyUnits, 1) * 1.3))
          },
          {
            type: 'donut', title: 'Energy Cost by Asset Category', icon: ChartPie, center: inr(t.energy),
            slices
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.2fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Asset Energy Details – ${r['assetId']} (${r['assetName']})`, icon: FileText, image: Snowflake,
          fields: [
            { label: 'Asset ID', value: r['assetId'], link: true }, { label: 'Energy Source', value: r['energySource'] },
            { label: 'Asset Name', value: r['assetName'] }, { label: 'Meter ID', value: r['meterId'] },
            { label: 'Category', value: r['category'] },
            { label: `${lastMonth} Consumption`, value: `${formatCell(monthlyOf.get(String(r['assetId']))?.at(-1) ?? 0, 'int')} ${unit(r)}` },
            { label: 'Location', value: r['location'] },
            { label: 'This Year Consumption', value: `${formatCell(r['consumption'], 'int')} ${unit(r)}` },
            { label: 'This Year Cost', value: inr(r['energyCost']), highlight: true }
          ]
        }],
        [(r) => {
          if (!r) return null;
          const monthly = monthlyOf.get(String(r['assetId'])) ?? [];
          const rate = toNumber(r['unitCost']);
          return {
            id: 'monthly', type: 'table', title: `Monthly Consumption & Cost (${r['assetName']})`, icon: CalendarDays,
            columns: [{ label: 'Month' }, { label: `Consumption (${unit(r)})`, type: 'int' }, { label: `Unit Cost (INR/${unit(r)})`, type: 'rate' }, { label: 'Energy Cost (INR)', type: 'money' }],
            rows: monthly.map((used, i) => [`${MONTHS_YTD[i]} ${FIN_YEAR}`, used, rate, Math.round(used * rate)])
          };
        }]
      ]
    }
  ]
};
};
