import { Box, ChartColumn, ChartPie, Clock, Coins, Factory, FileText, Gauge, KeyRound, List, Snowflake, TriangleAlert, CircleAlert } from 'lucide-angular';
import { FIN_YEAR, FinLedger, sampleDay } from 'shared-ui';
import { FinPageConfig, Row, Tone } from '../shared/fin.models';
import { inr, formatCell, hoursBetween, toNumber } from '../shared/fin-format';
import { C, CATEGORIES, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

const CAUSE_TONES: Record<string, Tone> = {
  'Equipment Failure': 'red', 'Preventive Maintenance': 'purple', 'Spare Parts Delay': 'amber', 'Power / Utility Issue': 'pink', 'Operator / Human Error': 'amber', Other: 'purple'
};

function compute(row: Row): Row {
  const downtime = hoursBetween(row['startTime'], row['endTime']);
  return { ...row, downtime, downtimeCost: Math.round(downtime * toNumber(row['costPerHour'])) };
}

export const DOWNTIME_COST = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const hoursElapsed = Math.max(24, (new Date(sampleDay(0) + 'T00:00:00').getTime() - new Date(`${FIN_YEAR}-01-01T00:00:00`).getTime()) / 3_600_000);
  const live = l.assets.filter((a) => a.status !== 'Disposed' && a.status !== 'In Storage').length;
  const availability = live ? Math.max(0, 100 - (t.downtimeHours / (live * hoursElapsed)) * 100) : 100;
  const ytd = l.downtime.filter((d) => d.startIso.startsWith(String(FIN_YEAR)));
  const causeTotals = new Map<string, number>();
  for (const d of ytd) causeTotals.set(d.cause, (causeTotals.get(d.cause) ?? 0) + Math.round(d.hours * d.costPerHour));
  const palette = [C.purple, C.blue, C.green, '#f5b700', C.pink, C.lavender];
  const sortedCauses = [...causeTotals.entries()].sort((a, b) => b[1] - a[1]);
  const slices = sortedCauses.slice(0, 5).map(([name, value], i) => ({ name, value, color: palette[i] }));
  const others = sortedCauses.slice(5).reduce((a, [, v]) => a + v, 0);
  if (others) slices.push({ name: 'Others', value: others, color: palette[5] });
  const cats = [...new Set(ytd.map((d) => d.category))].map((category) => {
    const list = ytd.filter((d) => d.category === category);
    const hours = list.reduce((a, d) => a + d.hours, 0);
    const cost = list.reduce((a, d) => a + Math.round(d.hours * d.costPerHour), 0);
    return { category, events: list.length, hours, avg: hours ? Math.round(cost / hours) : 0, cost };
  }).sort((a, b) => b.cost - a.cost);
  return {
  slug: 'downtime-cost',
  title: 'Downtime Cost',
  subtitle: 'Track asset unavailability, production loss and the financial impact of downtime.',
  icon: Clock,
  period: PERIOD_YTD,
  addLabel: 'Add Downtime',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Downtime Cost', value: inr(t.downtime), icon: Coins, tone: 'purple' },
    { label: 'Total Downtime', value: `${formatCell(t.downtimeHours, 'dec1')} hrs`, icon: TriangleAlert, tone: 'red' },
    { label: 'No. of Downtime Events', value: String(t.downtimeEvents), icon: KeyRound, tone: 'purple' },
    { label: 'Avg. Cost per Hour', value: `${inr(t.downtimeHours ? Math.round(t.downtime / t.downtimeHours) : 0)} /hr`, icon: ChartColumn, tone: 'purple' },
    { label: 'Asset Availability', value: `${availability.toFixed(1)}%`, icon: Gauge, tone: 'green', valueTone: 'good' },
    { label: 'Avg. Downtime per Event', value: `${formatCell(t.downtimeEvents ? t.downtimeHours / t.downtimeEvents : 0, 'dec1')} hrs`, icon: Factory, tone: 'purple' }
  ],
  tabs: [
    { label: 'Downtime Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset', icon: Clock, view: { kind: 'group', by: 'assetName' } },
    { label: 'By Downtime Cause', icon: CircleAlert, view: { kind: 'group', by: 'cause' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'Trend & Analysis', icon: ChartColumn, view: { kind: 'widgets', ids: ['trend', 'byCause', 'summary'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'eventId', label: 'Event ID', link: true },
      { key: 'assetId', label: 'Asset ID' },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'cause', label: 'Downtime Cause', pill: CAUSE_TONES },
      { key: 'startTime', label: 'Start Time', type: 'datetime', required: true },
      { key: 'endTime', label: 'End Time', type: 'datetime', required: true },
      { key: 'downtime', label: 'Downtime (hrs)', type: 'dec1', computed: true },
      { key: 'costPerHour', label: 'Cost per Hour (INR)', type: 'money', required: true },
      { key: 'downtimeCost', label: 'Downtime Cost (INR)', type: 'money', bold: true, computed: true },
      { key: 'status', label: 'Status', status: true, options: ['Closed', 'Open'] },
      { key: 'location', label: 'Location', hidden: true }
    ],
    rows: l.downtime.map((d, i) =>
      compute({ eventId: `DT-${String(i + 1).padStart(4, '0')}`, assetId: d.tag, assetName: d.name, category: d.category, cause: d.cause, startTime: d.start, endTime: d.end, costPerHour: d.costPerHour, status: 'Closed', location: d.location })),
    idKey: 'eventId',
    dateKey: 'startTime',
    searchKeys: ['eventId', 'assetId', 'assetName', 'cause'],
    searchPlaceholder: 'Search by asset ID, asset name...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'cause', label: 'Downtime Cause' }, { key: 'status', label: 'Status' }],
    compute,
    defaults: () => ({ category: 'HVAC', cause: 'Component Failure', status: 'Open' }),
    card: { title: 'eventId', subtitle: 'assetName', figure: 'downtimeCost', figureLabel: 'Downtime Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Downtime Cost Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)',
            series: [bars('Downtime Cost (INR)', l.monthly.downtime), line('Downtime (hrs)', l.monthly.downtimeHours)],
            rightMax: Math.max(10, Math.ceil(Math.max(...l.monthly.downtimeHours, 1) * 1.3))
          },
          {
            id: 'byCause', type: 'donut', title: 'Downtime Cost by Cause', icon: ChartPie, center: inr(t.downtime),
            slices
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          type: 'kv', title: `Downtime Event Details – ${r['assetId']} (${r['assetName']})`, icon: FileText, image: Snowflake,
          fields: [
            { label: 'Asset ID', value: r['assetId'], link: true }, { label: 'Downtime Cause', value: r['cause'] },
            { label: 'Asset Name', value: r['assetName'] }, { label: 'Start Time', value: r['startTime'] },
            { label: 'Category', value: r['category'] }, { label: 'End Time', value: r['endTime'] },
            { label: 'Location', value: r['location'] }, { label: 'Downtime Duration', value: `${formatCell(r['downtime'], 'dec1')} hrs` },
            { label: 'Downtime Cost', value: inr(r['downtimeCost']), highlight: true }
          ]
        }],
        [{
          id: 'summary', type: 'table', title: 'Downtime Summary by Asset Category', icon: FileText,
          columns: [{ label: 'Asset Category' }, { label: 'Events', type: 'int' }, { label: 'Downtime (hrs)', type: 'dec1' }, { label: 'Avg. Cost/hr (INR)', type: 'money' }, { label: 'Downtime Cost (INR)', type: 'money' }, { label: '% of Total', type: 'percent' }],
          rows: cats.map((c) => [c.category, c.events, Math.round(c.hours * 10) / 10, c.avg, c.cost, t.downtime ? Math.round((c.cost / t.downtime) * 1000) / 10 : 0]),
          total: ['Total', t.downtimeEvents, Math.round(t.downtimeHours * 10) / 10, t.downtimeHours ? Math.round(t.downtime / t.downtimeHours) : 0, t.downtime, 100]
        }]
      ]
    }
  ]
};
};
