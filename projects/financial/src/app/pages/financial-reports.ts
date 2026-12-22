import {
  Boxes, CalendarDays, ChartColumn, ChartNoAxesColumn, Clock, Coins, FileText, History, Layers, LayoutDashboard, Recycle, Settings, SquarePen, Target,
  TrendingDown, TrendingUp, Trophy, Users, Wrench, Zap
} from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { FinLedger } from 'shared-ui';
import { inr } from '../shared/fin-format';
import { C, MONTHS_YTD, PERIOD_YTD, bars, line } from './common';

export const FINANCIAL_REPORTS = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const mo = l.monthly;
  const opexMonthly = mo.maintenance.map((_, i) => mo.maintenance[i] + mo.parts[i] + mo.labor[i] + mo.energy[i] + mo.downtime[i]);
  const totalMonthly = opexMonthly.map((v, i) => v + mo.capex[i]);
  const ytdCapex = t.capex24;
  const top5 = [...l.tco].sort((a, b) => b.total - a.total).slice(0, 5);
  return {
  slug: 'financial-reports',
  title: 'Financial Reports',
  subtitle: 'Comprehensive financial reporting and analytics for assets, maintenance and lifecycle costs.',
  icon: FileText,
  period: PERIOD_YTD,
  addLabel: 'Generate Report',
  primaryTab: 2,
  actions: ['schedule', 'export'],
  kpis: [
    { label: 'Total Asset Value', value: inr(t.assetValue), icon: Coins, tone: 'purple' },
    { label: 'Total Opex (YTD)', value: inr(t.opex), icon: ChartColumn, tone: 'purple' },
    { label: 'Total Capex (Last 24 Months)', value: inr(ytdCapex), icon: Settings, tone: 'purple' },
    { label: 'Maintenance Cost (YTD)', value: inr(t.maintenance), icon: Wrench, tone: 'purple' },
    { label: 'Total Cost of Ownership', value: inr(t.tco), icon: TrendingUp, tone: 'purple' },
    { label: 'Opex as % of TCO', value: `${t.tco ? ((t.opex / t.tco) * 100).toFixed(1) : '0.0'}%`, icon: TrendingDown, tone: 'green', valueTone: 'good' }
  ],
  tabs: [
    { label: 'Report Dashboard', icon: LayoutDashboard, view: { kind: 'main' } },
    { label: 'Standard Reports', icon: FileText, view: { kind: 'widgets', ids: ['available'] } },
    { label: 'Custom Reports', icon: SquarePen, view: { kind: 'layout', rows: [{ cols: '1fr', cells: [[{ type: 'builder', title: 'Custom Report Builder', icon: SquarePen }]] }] } },
    { label: 'Scheduled Reports', icon: CalendarDays, view: { kind: 'layout', rows: [{ cols: '1fr', cells: [[{ type: 'schedules', title: 'Scheduled Reports', icon: CalendarDays }]] }] } },
    { label: 'Report History', icon: History, view: { kind: 'layout', rows: [{ cols: '1fr', cells: [[{ type: 'history', title: 'Report History', icon: History }]] }] } }
  ],
  layout: [
    {
      cols: 'minmax(0, 1fr) minmax(0, 1.1fr)',
      cells: [
        [{
          type: 'donut', title: 'Cost Breakdown (YTD)', icon: ChartColumn, center: inr(t.opex), centerLabel: 'Opex (YTD)',
          slices: [
            { name: 'Maintenance Cost', value: t.maintenance, color: C.purple }, { name: 'Spare Parts Cost', value: t.parts, color: C.blue },
            { name: 'Labor Cost', value: t.labor, color: C.green }, { name: 'Energy Cost', value: t.energy, color: C.orange },
            { name: 'Downtime Cost', value: t.downtime, color: C.pink }
          ]
        }],
        [{
          type: 'combo', title: 'Monthly Financial Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)',
          series: [
            bars('Total Cost (INR)', totalMonthly),
            line('Opex (INR)', opexMonthly, C.blue, 'left')
          ]
        }]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1.1fr)',
      cells: [
        [{
          id: 'available', type: 'reports', title: 'Available Reports', icon: FileText,
          items: [
            { title: 'Asset Financial Summary', desc: 'Overall asset value, Capex, Opex and TCO summary', icon: ChartNoAxesColumn, slug: 'net-book-value' },
            { title: 'Maintenance Cost Report', desc: 'Planned vs. unplanned maintenance cost analysis', icon: Wrench, slug: 'maintenance-cost' },
            { title: 'Spare Parts Cost Report', desc: 'Spare parts consumption and cost trend', icon: Boxes, slug: 'spare-parts-costs' },
            { title: 'Labor Cost Report', desc: 'Labor hours, cost and utilization analysis', icon: Users, slug: 'labor-cost' },
            { title: 'Energy Cost Report', desc: 'Energy consumption and cost by asset/facility', icon: Zap, slug: 'energy-cost' },
            { title: 'Downtime Cost Report', desc: 'Downtime duration and financial impact', icon: Clock, slug: 'downtime-cost' },
            { title: 'Depreciation & Book Value Report', desc: 'Depreciation, accumulated depreciation and net book value', icon: Coins, slug: 'accumulated-depreciation' },
            { title: 'Disposal & Gain/Loss Report', desc: 'Disposal transactions and gain/loss summary', icon: Recycle, slug: 'disposal-value' },
            { title: 'TCO Report', desc: 'Total cost of ownership by asset or category', icon: Layers, slug: 'total-cost-of-ownership' },
            { title: 'Budget vs. Actual Report', desc: 'CAPEX/OPEX budget utilization and variance', icon: Target, slug: 'budget-capex-planning' }
          ]
        }],
        [
          {
            type: 'table', title: 'Top 5 Assets by Total Cost', icon: Trophy, numbered: true,
            columns: [{ label: 'Asset ID' }, { label: 'Asset Name' }, { label: 'Category' }, { label: 'Total Cost (INR)', type: 'money', bar: true }],
            rows: top5.map((r) => [r.tag, r.name, r.category, r.total])
          },
          { type: 'history', title: 'Report History', icon: History }
        ]
      ]
    }
  ]
};
};
