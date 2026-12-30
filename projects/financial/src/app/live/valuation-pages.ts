import { ChartColumn, ChartPie, ChartSpline, Box, CircleCheck, Clock, Coins, FileText, Gauge, List, Recycle, Scale, ShieldCheck, Tag, TrendingDown, TrendingUp, TriangleAlert } from 'lucide-angular';
import { reportsTab, DISPOSAL_TONES } from '../pages/common';
import { Column, Filter, FinPageConfig, Kpi, Row, Tab, WidgetDef } from '../shared/fin.models';
import { inr, signTone } from '../shared/fin-format';

// Revaluation, Impairment and Disposal (Gain/Loss) have no design of their own: they use the layout of the other registers.
// The figures are filled in by live-specs.ts.

const kpi = (label: string, icon: Kpi['icon'], tone: Kpi['tone'], valueTone?: Kpi['valueTone']): Kpi => ({ label, value: '-', icon, tone, valueTone });

interface PageParts {
  slug: string;
  title: string;
  subtitle: string;
  icon: Kpi['icon'];
  addLabel: string;
  kpis: Kpi[];
  by: { label: string; key: string };
  columns: Column[];
  idKey: string;
  filters: Filter[];
  trend: string;
  donut: string;
  figure: { key: string; label: string };
  details: (row: Row) => { title: string; fields: { label: string; value: Row[string]; tone?: 'good' | 'bad'; highlight?: boolean }[] };
}

function page(p: PageParts): FinPageConfig {
  const details: WidgetDef = (r) => r && { id: 'details', type: 'kv', icon: FileText, badge: String(r['status'] ?? ''), ...p.details(r) };
  const tabs: Tab[] = [
    { label: 'Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: p.by.label, icon: ChartPie, view: { kind: 'group', by: p.by.key } },
    { label: 'Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byCategory'] } },
    reportsTab()
  ];
  return {
    slug: p.slug, title: p.title, subtitle: p.subtitle, icon: p.icon, period: { options: [] }, addLabel: p.addLabel, actions: ['import', 'export'], kpis: p.kpis, tabs,
    register: {
      columns: p.columns, rows: [], idKey: p.idKey, searchKeys: [...new Set([p.idKey, 'assetId', 'assetName', 'category'])], searchPlaceholder: 'Search by asset ID, asset name...',
      filters: p.filters, editable: true, card: { title: p.idKey, subtitle: 'assetName', figure: p.figure.key, figureLabel: p.figure.label }
    },
    layout: [
      {
        cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
        cells: [
          [{ type: 'register' }],
          [
            { id: 'trend', type: 'combo', title: p.trend, icon: ChartColumn, labels: [], series: [], yTitle: 'Amount (INR)' },
            { id: 'byCategory', type: 'donut', title: p.donut, icon: ChartPie, slices: [], center: '-' }
          ]
        ]
      },
      { cols: '1fr', cells: [[details]] }
    ]
  };
}

const REVIEW: Column = { key: 'status', label: 'Status', status: true };
const signed = (r: Row, key: string) => ({ value: inr(r[key], 'gainloss'), tone: signTone(r[key], 'gainloss') ?? undefined });

export const VALUATION_PAGES: Record<string, () => FinPageConfig> = {
  revaluation: () =>
    page({
      slug: 'revaluation', title: 'Revaluation', subtitle: 'Record the fair value of assets and its effect on the book value, the revaluation reserve and the result.', icon: Scale,
      addLabel: 'Add Revaluation',
      kpis: [
        kpi('Total Revaluations', List, 'purple'), kpi('Approved', CircleCheck, 'green'), kpi('Waiting for Approval', Clock, 'amber'), kpi('Fair Value', Coins, 'green'),
        kpi('Net Change', TrendingUp, 'purple'), kpi('Revaluation Reserve', ShieldCheck, 'blue')
      ],
      by: { label: 'By Valuation Method', key: 'valuationMethod' },
      columns: [
        { key: 'revaluationId', label: 'Revaluation ID', link: true }, { key: 'assetId', label: 'Asset ID' }, { key: 'assetName', label: 'Asset Name' }, { key: 'category', label: 'Category' },
        { key: 'date', label: 'Valuation Date', type: 'date' }, { key: 'carryingAmount', label: 'Carrying Amount (INR)', type: 'money' }, { key: 'fairValue', label: 'Fair Value (INR)', type: 'money', bold: true },
        { key: 'surplus', label: 'Surplus / (Deficit) (INR)', type: 'gainloss' }, REVIEW, { key: 'location', label: 'Location', hidden: true }, { key: 'changePct', label: 'Change %', type: 'percent', hidden: true },
        { key: 'reserveEffect', label: 'Revaluation Reserve (INR)', type: 'gainloss', hidden: true }, { key: 'profitLoss', label: 'Profit / (Loss) (INR)', type: 'gainloss', hidden: true },
        { key: 'remainingLife', label: 'Remaining Useful Life (Years)', type: 'decimal', hidden: true }, { key: 'valuationMethod', label: 'Valuation Method', hidden: true },
        { key: 'valuer', label: 'Valuer', hidden: true }, { key: 'reason', label: 'Reason', hidden: true }, { key: 'decidedBy', label: 'Decided By', hidden: true },
        { key: 'decidedOn', label: 'Decided On', type: 'date', hidden: true }
      ],
      idKey: 'revaluationId',
      filters: [{ key: 'category', label: 'Asset Category' }, { key: 'valuationMethod', label: 'Valuation Method' }, { key: 'status', label: 'Status' }],
      trend: 'Approved Revaluations', donut: 'Net Change by Category', figure: { key: 'fairValue', label: 'Fair Value' },
      details: (r) => ({
        title: `Revaluation Details – ${r['revaluationId']} (${r['assetName']})`,
        fields: [
          { label: 'Asset ID', value: r['assetId'] }, { label: 'Valuation Date', value: r['date'] }, { label: 'Valuation Method', value: r['valuationMethod'] }, { label: 'Valuer', value: r['valuer'] },
          { label: 'Carrying Amount', value: inr(r['carryingAmount']) }, { label: 'Fair Value', value: inr(r['fairValue']), highlight: true }, { label: 'Surplus / (Deficit)', ...signed(r, 'surplus') },
          { label: 'To Revaluation Reserve', ...signed(r, 'reserveEffect') }, { label: 'To Profit / (Loss)', ...signed(r, 'profitLoss') }, { label: 'Remaining Life (Years)', value: r['remainingLife'] },
          { label: 'Reason', value: r['reason'] }, { label: 'Decided By', value: r['decidedBy'] ? `${r['decidedBy']} (${r['decidedOn'] ?? '-'})` : '-' }
        ]
      })
    }),
  impairment: () =>
    page({
      slug: 'impairment', title: 'Impairment', subtitle: 'Test assets for impairment and record the loss when the recoverable amount is below the book value.', icon: TrendingDown,
      addLabel: 'Add Impairment Test',
      kpis: [
        kpi('Impairment Tests', List, 'purple'), kpi('Approved', CircleCheck, 'green'), kpi('Waiting for Approval', Clock, 'amber'), kpi('Assets Impaired', TriangleAlert, 'red'),
        kpi('Impairment Loss', TrendingDown, 'red', 'bad'), kpi('Loss % of Carrying Amount', Gauge, 'purple')
      ],
      by: { label: 'By Indicator', key: 'indicator' },
      columns: [
        { key: 'impairmentId', label: 'Impairment ID', link: true }, { key: 'assetId', label: 'Asset ID' }, { key: 'assetName', label: 'Asset Name' }, { key: 'category', label: 'Category' },
        { key: 'date', label: 'Test Date', type: 'date' }, { key: 'carryingAmount', label: 'Carrying Amount (INR)', type: 'money' }, { key: 'recoverableAmount', label: 'Recoverable Amount (INR)', type: 'money' },
        { key: 'loss', label: 'Impairment Loss (INR)', type: 'money', bold: true }, REVIEW, { key: 'location', label: 'Location', hidden: true },
        { key: 'fairValueLessCosts', label: 'Fair Value less Costs of Disposal (INR)', type: 'money', hidden: true }, { key: 'valueInUse', label: 'Value in Use (INR)', type: 'money', hidden: true },
        { key: 'reserveEffect', label: 'Revaluation Reserve (INR)', type: 'gainloss', hidden: true }, { key: 'profitLoss', label: 'Profit / (Loss) (INR)', type: 'gainloss', hidden: true },
        { key: 'remainingLife', label: 'Remaining Useful Life (Years)', type: 'decimal', hidden: true }, { key: 'indicator', label: 'Indicator', hidden: true }, { key: 'reason', label: 'Reason', hidden: true },
        { key: 'decidedBy', label: 'Decided By', hidden: true }, { key: 'decidedOn', label: 'Decided On', type: 'date', hidden: true }
      ],
      idKey: 'impairmentId',
      filters: [{ key: 'category', label: 'Asset Category' }, { key: 'indicator', label: 'Indicator' }, { key: 'status', label: 'Status' }],
      trend: 'Approved Impairment Losses', donut: 'Impairment Loss by Category', figure: { key: 'loss', label: 'Impairment Loss' },
      details: (r) => ({
        title: `Impairment Details – ${r['impairmentId']} (${r['assetName']})`,
        fields: [
          { label: 'Asset ID', value: r['assetId'] }, { label: 'Test Date', value: r['date'] }, { label: 'Indicator', value: r['indicator'] }, { label: 'Carrying Amount', value: inr(r['carryingAmount']) },
          { label: 'Fair Value less Costs of Disposal', value: inr(r['fairValueLessCosts']) }, { label: 'Value in Use', value: inr(r['valueInUse']) },
          { label: 'Recoverable Amount', value: inr(r['recoverableAmount']) }, { label: 'Impairment Loss', value: inr(r['loss']), highlight: true },
          { label: 'To Revaluation Reserve', ...signed(r, 'reserveEffect') }, { label: 'To Profit / (Loss)', ...signed(r, 'profitLoss') }, { label: 'Reason', value: r['reason'] },
          { label: 'Decided By', value: r['decidedBy'] ? `${r['decidedBy']} (${r['decidedOn'] ?? '-'})` : '-' }
        ]
      })
    }),
  'disposal-gain-loss': () =>
    page({
      slug: 'disposal-gain-loss', title: 'Disposal (Gain/Loss)', subtitle: 'The gain or loss of each disposed asset: disposal value less book value and cost of disposal.', icon: Recycle,
      addLabel: 'Add Disposal',
      kpis: [
        kpi('Assets Disposed', Recycle, 'purple'), kpi('Book Value (Disposed Assets)', Tag, 'purple'), kpi('Disposal Value', Coins, 'green'), kpi('Total Gain', TrendingUp, 'green', 'good'),
        kpi('Total Loss', TrendingDown, 'red', 'bad'), kpi('Net Gain / (Loss)', Scale, 'purple')
      ],
      by: { label: 'By Disposal Type', key: 'disposalType' },
      columns: [
        { key: 'assetId', label: 'Asset ID', link: true }, { key: 'assetName', label: 'Asset Name' }, { key: 'category', label: 'Category' }, { key: 'disposalType', label: 'Disposal Type', pill: DISPOSAL_TONES },
        { key: 'disposalDate', label: 'Disposal Date', type: 'date' }, { key: 'bookValue', label: 'Book Value (INR)', type: 'money' }, { key: 'disposalValue', label: 'Disposal Value (INR)', type: 'money' },
        { key: 'disposalCost', label: 'Cost of Disposal (INR)', type: 'money' }, { key: 'netGainLoss', label: 'Net Gain / (Loss) (INR)', type: 'gainloss' }, REVIEW,
        { key: 'originalCost', label: 'Original Cost (INR)', type: 'money', hidden: true }, { key: 'accumDep', label: 'Accum. Depreciation (INR)', type: 'money', hidden: true },
        { key: 'revaluation', label: 'Revaluation (INR)', type: 'gainloss', hidden: true }, { key: 'impairment', label: 'Impairment Loss (INR)', type: 'money', hidden: true },
        { key: 'gainLoss', label: 'Gain / (Loss) before Costs (INR)', type: 'gainloss', hidden: true }, { key: 'result', label: 'Result', hidden: true },
        { key: 'reserve', label: 'Revaluation Reserve Released (INR)', type: 'money', hidden: true }, { key: 'requestNo', label: 'Disposal Request', hidden: true }
      ],
      idKey: 'assetId',
      filters: [{ key: 'category', label: 'Asset Category' }, { key: 'disposalType', label: 'Disposal Type' }, { key: 'result', label: 'Result' }],
      trend: 'Net Gain / (Loss) Trend', donut: 'Disposal Value by Type', figure: { key: 'disposalValue', label: 'Disposal Value' },
      details: (r) => ({
        title: `Gain / Loss Details – ${r['assetId']} (${r['assetName']})`,
        fields: [
          { label: 'Disposal Type', value: r['disposalType'] }, { label: 'Disposal Date', value: r['disposalDate'] }, { label: 'Original Cost', value: inr(r['originalCost']) },
          { label: 'Accum. Depreciation', value: inr(r['accumDep']) }, { label: 'Revaluation', ...signed(r, 'revaluation') }, { label: 'Impairment Loss', value: inr(r['impairment']) },
          { label: 'Book Value', value: inr(r['bookValue']) }, { label: 'Disposal Value', value: inr(r['disposalValue']) }, { label: 'Cost of Disposal', value: inr(r['disposalCost']) },
          { label: 'Net Gain / (Loss)', ...signed(r, 'netGainLoss'), highlight: true }, { label: 'Revaluation Reserve Released', value: inr(r['reserve']) }, { label: 'Disposal Request', value: r['requestNo'] }
        ]
      })
    })
};
