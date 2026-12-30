import {
  Activity, Award, BadgeDollarSign, Box, ChartColumnIncreasing, CircleCheck, ClipboardCheck, Coins, Info, Layers, Package, Radio, Settings,
  ShieldCheck, Sparkles, Square, Target, Timer, TriangleAlert, Trophy, Wrench, Settings2,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { DASH, kpiDelta, money, pct, share, unitValue } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/kpis-insights (KpisInsightsResponse) =====
interface Card { value: number | null; unit: string; change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean }
interface Slice { key: string; name: string; count: number; percent: number }
export interface KpisInsightsDto {
  currency: string | null;
  cards: { assetHealth: Card; maintenanceSla: Card; inspectionCompliance: Card; operationalEfficiency: Card; assetUtilization: Card; overallCompliance: Card };
  kpis: { key: string; name: string; unit: string; current: number | null; comparison: string; target: number | null; status: string | null }[];
  trends: { month: string; label: string; assetHealth: number | null; maintenanceSla: number | null; operationalEfficiency: number | null }[];
  insights: { key: string; tone: string; message: string }[];
  modules: { key: string; name: string; percent: number | null; measure: string }[];
  sla: { total: number; adherence: number | null; items: Slice[] };
  value: { maintenanceCostYtd: Card; netBookValue: Card; assetRoi: Card };
  health: { overall: number | null; assets: number; bands: Slice[]; categories: { name: string; assets: number; rated: number; score: number | null }[] };
  topSites: { rank: number; id: string; name: string; assetHealth: number | null; sla: number | null; utilization: number | null }[];
  focusAreas: { rank: number; key: string; message: string }[];
}

const MODULE_ICONS: Record<string, typeof Box> = { assets: Box, maintenance: Wrench, inspection: ClipboardCheck, inventory: Package, wip: Settings, iot: Radio, compliance: ShieldCheck };
const SLA_TONES: Record<string, Tone> = { within: 'green', 'at-risk': 'amber', breached: 'red' };
const BAND_TONES: Record<string, Tone> = { healthy: 'green', watch: 'amber', critical: 'red', 'not-rated': 'grey' };
const BAND_LABELS: Record<string, string> = { healthy: 'Healthy (≥ 90%)', watch: 'Watch (70 – 89%)', critical: 'Critical (< 70%)', 'not-rated': 'Not Rated' };
const INSIGHT_LOOK: Record<string, { icon: typeof Info; tone: Tone }> = {
  positive: { icon: CircleCheck, tone: 'green' },
  negative: { icon: TriangleAlert, tone: 'amber' },
  neutral: { icon: Info, tone: 'blue' },
};

/** A site figure as a coloured status: green from `good` up */
const scored = (v: number | null, good: number): Cell => (v == null ? DASH : { text: pct(v), status: (v >= good ? 'green' : 'amber') as Tone });

export function buildKpisInsights(d: KpisInsightsDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const cur = d?.currency ?? null;
  const trends = d?.trends ?? [];
  const sla = d?.sla;
  const health = d?.health;
  const value = d?.value;
  const card = (k: Card | undefined) => ({ value: unitValue(k?.value, k?.unit ?? '%', cur), ...kpiDelta(k) });

  return {
    crumb: 'KPIs & Insights',
    title: 'Dashboard – KPIs & Insights',
    subtitle: 'Consolidated performance metrics, trends and actionable insights across assets, maintenance, operations and compliance.',
    icon: ChartColumnIncreasing,
    filters: { organization: true, site: true, period: ctx.periodLabel || 'Last 30 Days', periodLabel: 'Period' },
    kpis: [
      { label: 'Asset Health', icon: Activity, tone: 'purple', ...card(c?.assetHealth) },
      { label: 'Maintenance SLA', icon: Wrench, tone: 'purple', ...card(c?.maintenanceSla) },
      { label: 'Inspection Compliance', icon: ShieldCheck, tone: 'purple', ...card(c?.inspectionCompliance) },
      { label: 'Operational Efficiency', icon: Settings2, tone: 'purple', ...card(c?.operationalEfficiency) },
      { label: 'Asset Utilization', icon: Layers, tone: 'purple', ...card(c?.assetUtilization) },
      { label: 'Overall Compliance', icon: Award, tone: 'purple', ...card(c?.overallCompliance) },
    ],
    panels: [
      {
        title: 'Key Performance Indicators', icon: Target, span: 4,
        widgets: [{
          kind: 'table',
          columns: [{ label: 'KPI' }, { label: 'Current', align: 'right' }, { label: 'Target', align: 'right' }, { label: 'Status', align: 'center' }],
          rows: (d?.kpis ?? []).map((k) => [
            k.name, unitValue(k.current, k.unit, cur),
            k.target == null ? DASH : `${k.comparison === 'AtMost' ? '≤' : '≥'} ${unitValue(k.target, k.unit, cur)}`,
            k.status === 'On Target' ? { text: '', check: true } : k.status ? { text: k.status, status: 'red' as Tone } : DASH,
          ]),
        }],
      },
      {
        title: `KPI Trends (Last ${trends.length || 6} Months)`, icon: ChartColumnIncreasing, span: 4,
        widgets: [{
          kind: 'chart', mark: 'line', labels: trends.map((t) => t.label), min: 0, max: 100, format: 'pct', badge: pct(c?.assetHealth.value), legend: true, height: 210,
          series: [
            { name: 'Asset Health', values: trends.map((t) => t.assetHealth ?? 0), tone: 'purple' },
            { name: 'Maintenance SLA', values: trends.map((t) => t.maintenanceSla ?? 0), tone: 'blue' },
            { name: 'Operational Efficiency', values: trends.map((t) => t.operationalEfficiency ?? 0), tone: 'green', area: true },
          ],
        }],
      },
      {
        title: 'Top Insights', icon: Sparkles, span: 4,
        widgets: [{ kind: 'alerts', items: (d?.insights ?? []).map((i) => ({ ...(INSIGHT_LOOK[i.tone] ?? INSIGHT_LOOK['neutral']), soft: true, text: i.message })) }],
      },
      {
        title: 'Performance by Module', icon: ChartColumnIncreasing, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: (d?.modules ?? []).map((m) => ({ label: m.name, value: pct(m.percent), pct: Math.max(0, Math.min(100, m.percent ?? 0)), icon: MODULE_ICONS[m.key] ?? Box })) }],
      },
      {
        title: 'SLA Performance', icon: Timer, span: 4,
        widgets: [{
          kind: 'donut', center: pct(sla?.adherence), centerLabel: 'SLA Adherence',
          slices: (sla?.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: SLA_TONES[s.key] ?? 'grey', text: pct(s.percent), pct: '' })),
        }],
      },
      {
        title: 'Cost & Value Insights', icon: Coins, span: 4,
        widgets: [{ kind: 'tiles', items: [
          { icon: BadgeDollarSign, label: 'Maintenance Cost (YTD)', value: money(value?.maintenanceCostYtd.value ?? (value ? null : 0), cur), tone: 'purple', ...kpiDelta(value?.maintenanceCostYtd) },
          { icon: Layers, label: 'Net Book Value (Assets)', value: money(value?.netBookValue.value ?? (value ? null : 0), cur), tone: 'purple', ...kpiDelta(value?.netBookValue) },
          { icon: ChartColumnIncreasing, label: 'Asset ROI', value: pct(value?.assetRoi.value), tone: 'purple' },
        ] }],
      },
      {
        title: 'Asset Health by Category', icon: Layers, span: 4, ratio: [1, 1],
        widgets: [
          { kind: 'gauge', value: health?.overall ?? 0, text: pct(health?.overall), label: 'Asset Health', style: 'health' },
          { kind: 'stats', rows: (health?.bands ?? []).map((b) => ({ label: BAND_LABELS[b.key] ?? b.name, value: `${b.count} ${share(b.percent)}`, icon: Square, tone: BAND_TONES[b.key] ?? 'grey' })) },
        ],
      },
      {
        title: 'Top Performing Sites', icon: Trophy, span: 4,
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Rank', align: 'center' }, { label: 'Site' }, { label: 'Asset Health', align: 'center' }, { label: 'SLA', align: 'center' }, { label: 'Utilization', align: 'center' }],
          rows: (d?.topSites ?? []).map((s) => [{ text: '', rank: s.rank }, s.name, scored(s.assetHealth, 80), scored(s.sla, 90), scored(s.utilization, 70)]),
        }],
      },
      {
        title: 'Focus Areas & Actions', icon: Target, span: 4,
        widgets: [{ kind: 'alerts', items: (d?.focusAreas ?? []).map((f) => ({ icon: TriangleAlert, tone: (f.rank === 1 ? 'red' : 'amber') as Tone, num: f.rank, text: f.message })) }],
      },
    ],
  };
}
