import { Box, ChartColumn, ChartPie, Clock, Coins, FileText, HardHat, List, Users, Wrench, ClipboardList } from 'lucide-angular';
import { FIN_YEAR, FinLedger } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { formatCell, inr, toNumber } from '../shared/fin-format';
import { C, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

function compute(row: Row): Row {
  return { ...row, laborCost: Math.round(toNumber(row['hours']) * toNumber(row['laborRate']) * 100) / 100 };
}

export const LABOR_COST = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const cost = (x: { hours: number; rate: number }) => Math.round(x.hours * x.rate);
  const ytd = l.labor.filter((x) => x.iso.startsWith(String(FIN_YEAR)));
  const kindRows = (['Preventive', 'Corrective', 'Condition-based'] as const).map((kd) => {
    const list = ytd.filter((x) => x.kind === kd);
    const hours = list.reduce((a, x) => a + x.hours, 0);
    const total = list.reduce((a, x) => a + cost(x), 0);
    return { label: kd === 'Condition-based' ? 'Condition-based / Inspection' : `${kd} Maintenance`, hours, total, avg: hours ? Math.round((total / hours) * 10) / 10 : 0 };
  });
  const sumHours = kindRows.reduce((a, x) => a + x.hours, 0);
  const sumTotal = kindRows.reduce((a, x) => a + x.total, 0);
  return {
  slug: 'labor-cost',
  title: 'Labor Cost',
  subtitle: 'Track and analyze labor expenses (internal and external) for asset maintenance, operations and projects.',
  icon: HardHat,
  period: PERIOD_YTD,
  addLabel: 'Add Labor Entry',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Labor Cost', value: inr(t.labor), icon: Coins, tone: 'purple' },
    { label: 'Internal Labor Cost', value: inr(t.laborInternal), icon: Users, tone: 'green' },
    { label: 'External Labor Cost', value: inr(t.laborExternal), icon: HardHat, tone: 'amber' },
    { label: 'Total Labor Hours', value: `${formatCell(Math.round(t.laborHours), 'int')} hrs`, icon: Wrench, tone: 'purple' },
    { label: 'Avg. Labor Rate', value: `INR ${t.laborHours ? (t.labor / t.laborHours).toFixed(1) : '0.0'} /hr`, icon: Clock, tone: 'purple' },
    { label: '% of Total Opex', value: `${t.opex ? ((t.labor / t.opex) * 100).toFixed(1) : '0.0'}%`, icon: ChartColumn, tone: 'purple', valueTone: 'good' }
  ],
  tabs: [
    { label: 'Labor Cost Register', icon: List, view: { kind: 'main' } },
    { label: 'By Work Order', icon: ClipboardList, view: { kind: 'group', by: 'workOrder' } },
    { label: 'By Asset', icon: Box, view: { kind: 'group', by: 'assetName' } },
    { label: 'By Technician / Team', icon: Users, view: { kind: 'group', by: 'technician' } },
    { label: 'Time & Effort Analysis', icon: Clock, view: { kind: 'widgets', ids: ['trend', 'byType', 'breakdown'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'workOrder', label: 'Work Order No.', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'laborType', label: 'Labor Type', pill: { Internal: 'green', External: 'purple' } },
      { key: 'technician', label: 'Technician / Team', required: true },
      { key: 'hours', label: 'Hours', type: 'dec1', required: true },
      { key: 'laborRate', label: 'Labor Rate (INR/hr)', type: 'decimal', required: true },
      { key: 'laborCost', label: 'Labor Cost (INR)', type: 'decimal', bold: true, computed: true },
      { key: 'status', label: 'Status', status: true, options: ['Completed', 'In Progress', 'Pending'] }
    ],
    rows: l.labor.map((x) =>
      compute({ workOrder: x.workOrder, assetName: x.asset, laborType: x.type, technician: x.technician, hours: x.hours, laborRate: x.rate, status: x.status })),
    idKey: 'workOrder',
    searchKeys: ['workOrder', 'assetName', 'technician'],
    searchPlaceholder: 'Search by WO No., asset, technician...',
    filters: [{ key: 'laborType', label: 'Cost Type' }, { key: 'technician', label: 'Team' }, { key: 'status', label: 'Status' }],
    editable: true,
    compute,
    defaults: () => ({ laborType: 'Internal', laborRate: 750, status: 'In Progress' }),
    card: { title: 'workOrder', subtitle: 'assetName', figure: 'laborCost', figureLabel: 'Labor Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Labor Cost Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)',
            series: [
              bars('Labor Cost (INR)', l.monthly.labor),
              line('Labor Hours', l.monthly.laborHours)
            ],
            rightMax: Math.max(10, Math.ceil(Math.max(...l.monthly.laborHours, 1) * 1.3))
          },
          {
            id: 'byType', type: 'donut', title: 'Labor Cost by Type', icon: ChartPie, center: inr(t.labor),
            slices: [{ name: 'Internal Labor', value: t.laborInternal, color: C.purple }, { name: 'External Labor', value: t.laborExternal, color: C.sky }]
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          type: 'kv', title: `Labor Cost Details – ${r['workOrder']}`, icon: FileText, image: HardHat,
          fields: [
            { label: 'Work Order No.', value: r['workOrder'], link: true }, { label: 'Labor Hours', value: `${formatCell(r['hours'], 'dec1')} hrs` },
            { label: 'Asset Name', value: r['assetName'] }, { label: 'Labor Rate', value: `INR ${formatCell(r['laborRate'], 'decimal')} /hr` },
            { label: 'Labor Type', value: r['laborType'] }, { label: 'Labor Cost', value: `INR ${formatCell(r['laborCost'], 'decimal')}`, highlight: true },
            { label: 'Technician', value: r['technician'] }, { label: 'Status', value: r['status'], status: true }
          ]
        }],
        [{
          id: 'breakdown', type: 'table', title: 'Labor Cost Breakdown', icon: FileText,
          columns: [{ label: 'Cost Element' }, { label: 'Hours', type: 'int' }, { label: 'Avg. Rate (INR/hr)', type: 'decimal' }, { label: 'Total Cost (INR)', type: 'money' }, { label: '% of Labor Cost', type: 'percent' }],
          rows: kindRows.map((x) => [x.label, Math.round(x.hours), x.avg, x.total, sumTotal ? Math.round((x.total / sumTotal) * 1000) / 10 : 0]),
          total: ['Total', Math.round(sumHours), sumHours ? Math.round((sumTotal / sumHours) * 10) / 10 : 0, sumTotal, 100]
        }]
      ]
    }
  ]
};
};
