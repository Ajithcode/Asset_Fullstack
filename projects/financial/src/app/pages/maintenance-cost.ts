import { Activity, ChartColumn, ChartPie, ChartSpline, Coins, Box, List, Settings, TriangleAlert, Trophy, Users, Wrench } from 'lucide-angular';
import { FinLedger } from 'shared-ui';
import { FinPageConfig } from '../shared/fin.models';
import { inr } from '../shared/fin-format';
import { C, CATEGORIES, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

export const MAINTENANCE_COST = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const rows = l.maintenance;
  const topAssets = [...l.tco].sort((a, b) => b.maintenance - a.maintenance).slice(0, 5);
  const monthlyPct = l.monthly.maintenance.map((v) => (t.assetValue ? Math.round(((v * 12) / t.assetValue) * 1000) / 10 : 0));
  const pctMax = Math.max(4, Math.ceil(Math.max(...monthlyPct, 1)) + 1);
  return {
  slug: 'maintenance-cost',
  title: 'Maintenance Cost',
  subtitle: 'Track and analyze maintenance expenses (preventive, corrective and condition-based) for assets.',
  icon: Wrench,
  period: PERIOD_YTD,
  addLabel: 'Add Cost',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Maintenance Cost', value: inr(t.maintenance), icon: Settings, tone: 'purple' },
    { label: 'Preventive Cost', value: inr(t.preventive), icon: Wrench, tone: 'green' },
    { label: 'Corrective Cost', value: inr(t.corrective), icon: TriangleAlert, tone: 'red' },
    { label: 'Condition-based Cost', value: inr(t.conditionBased), icon: Activity, tone: 'purple' },
    { label: 'Avg. Maintenance Cost per Asset', value: inr(t.assets ? Math.round(t.maintenance / t.assets) : 0), icon: Coins, tone: 'blue' },
    { label: '% of Asset Value', value: `${t.assetValue ? ((t.maintenance / t.assetValue) * 100).toFixed(1) : '0.0'}%`, icon: ChartPie, tone: 'purple', valueTone: 'good' }
  ],
  tabs: [
    { label: 'Maintenance Cost Register', icon: List, view: { kind: 'main' } },
    { label: 'Cost by Type', icon: ChartPie, view: { kind: 'group', by: 'maintenanceType' } },
    { label: 'Cost by Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'Cost by Vendor', icon: Users, view: { kind: 'group', by: 'vendor' } },
    { label: 'Trend & Forecast', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byType', 'top'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'workOrder', label: 'Work Order', link: true },
      { key: 'assetId', label: 'Asset ID' },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'maintenanceType', label: 'Maintenance Type', pill: { Preventive: 'green', Corrective: 'red', 'Condition-based': 'purple' } },
      { key: 'cost', label: 'Cost (INR)', type: 'money', bold: true, required: true },
      { key: 'vendor', label: 'Vendor / Team', required: true },
      { key: 'date', label: 'Date', type: 'date', required: true },
      { key: 'status', label: 'Status', status: true, options: ['Completed', 'In Progress', 'Pending'] }
    ],
    rows: rows.map((r) => ({ workOrder: r.code, assetId: r.tag, assetName: r.name, category: r.category, maintenanceType: r.kind, cost: r.cost, vendor: r.vendor, date: r.date, status: r.status })),
    idKey: 'workOrder',
    dateKey: 'date',
    searchKeys: ['workOrder', 'assetId', 'assetName', 'vendor'],
    searchPlaceholder: 'Search by Asset ID, name, vendor...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'maintenanceType', label: 'Maintenance Type' }, { key: 'status', label: 'Status' }],
    editable: true,
    defaults: () => ({ category: 'HVAC', maintenanceType: 'Preventive', status: 'In Progress' }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'cost', figureLabel: 'Maintenance Cost' }
  },
  layout: [{
    cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
    cells: [
      [{ type: 'register' }],
      [
        {
          id: 'byType', type: 'donut', title: 'Maintenance Cost by Type', icon: ChartPie, center: inr(t.maintenance),
          slices: [
            { name: 'Preventive', value: t.preventive, color: C.green },
            { name: 'Corrective', value: t.corrective, color: C.red },
            { name: 'Condition-based', value: t.conditionBased, color: C.violet }
          ]
        },
        {
          id: 'trend', type: 'combo', title: 'Maintenance Cost Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)', showValues: false,
          series: [
            bars('Cost (INR)', l.monthly.maintenance),
            line('Annualised % of Asset Value', monthlyPct)
          ],
          rightPercent: true, rightMin: 0, rightMax: pctMax
        },
        {
          id: 'top', type: 'table', title: 'Top Assets by Maintenance Cost', icon: Trophy, numbered: true,
          columns: [{ label: 'Asset Name' }, { label: 'Category' }, { label: 'Maintenance Cost (INR)', type: 'money' }],
          rows: topAssets.map((a) => [a.name, a.category, a.maintenance])
        }
      ]
    ]
  }]
};
};
